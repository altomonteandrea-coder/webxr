"""
Script ponte MQTT -> MongoDB (storico della smart factory).

Si iscrive ai topic delle macchine sul broker MQTT e salva tutto in MongoDB:
  - collezione "misure": ogni temperatura, con macchina e ora (time-series collection);
  - collezione "eventi": cambi di stato (ON/OFF/OFFLINE), comandi dal visore,
    inizio e fine degli allarmi di temperatura;
  - collezione "rilevamenti": cosa vede YOLO nell'app del visore (22 dicembre), un documento
    al secondo con postazione, modalità (visore/edge), numero di oggetti e classi con confidenza.

Regola "area occupata troppo a lungo" (23 dicembre): dai rilevamenti di YOLO il ponte capisce
quando c'è una persona nella postazione e scrive in "eventi" inizio_occupazione,
occupazione_lunga (superata la soglia di durata) e fine_occupazione (con la durata).
YOLO a volte "perde" la persona per un secondo o due anche se è ancora lì: per questo l'area
diventa libera solo dopo TOLLERANZA_S secondi di fila senza persone.

L'allarme si controlla qui (e non solo nel visore) perché lo script è sempre acceso:
registra gli allarmi anche quando nessuno indossa il visore.

Requisiti:  pip install paho-mqtt pymongo
Avvio:      python ponte_mongodb.py      (si ferma con Ctrl+C)
"""

import json
from datetime import datetime, timezone

import paho.mqtt.client as mqtt
from pymongo import MongoClient

# --- Configurazione ---
BROKER = "localhost"                      # Mosquitto sullo stesso PC; oppure "test.mosquitto.org" (porta 1883)
PORTA = 1884                              # porta di mosquitto/lab.conf (la 1883 è occupata dal servizio di Windows)
MONGO_URI = "mongodb://localhost:27017"   # MongoDB installato in locale
NOME_DB = "smart_factory"
SOGLIA_ALLARME = 32.0                     # gradi: stessa soglia del pannello nel visore
CLASSE_PERSONA = "person"                 # nome della classe nel modello YOLO (dataset COCO)
TOLLERANZA_S = 5                          # secondi senza persone prima di dire "area libera"
SOGLIA_OCCUPAZIONE_S = 60                 # oltre questa durata l'occupazione è "troppo lunga" (per le prove; in reparto qualche minuto)

# Topic: il "+" vale per qualsiasi macchina (macchina1, macchina2, ...)
TOPIC = [
    "unirc-diies-xr/+/temperatura",
    "unirc-diies-xr/+/stato",
    "unirc-diies-xr/+/comando",
    "unirc-diies-xr/rilevamenti/+",       # YOLO: un topic per postazione (scrivania1, ...)
]

# --- Collegamento a MongoDB ---
db = MongoClient(MONGO_URI)[NOME_DB]

# La collezione "misure" è una time-series collection: MongoDB la ottimizza per dati
# che arrivano a intervalli regolari (ora = quando, macchina = di chi è la misura).
if "misure" not in db.list_collection_names():
    db.create_collection(
        "misure",
        timeseries={"timeField": "ora", "metaField": "macchina", "granularity": "seconds"},
    )
misure = db["misure"]
eventi = db["eventi"]
rilevamenti = db["rilevamenti"]

# Ultimo stato noto e allarme in corso, per ogni macchina
ultimo_stato = {}      # es. {"macchina1": "ON"}
allarme_in_corso = {}  # es. {"macchina1": {"inizio": datetime, "massima": 33.1}}
occupazione = {}       # es. {"scrivania1": {"inizio": datetime, "ultimo_visto": datetime, "lunga": False}}


def adesso():
    return datetime.now(timezone.utc)


def salva_evento(macchina, tipo, **dettagli):
    """Scrive un evento nella collezione "eventi" e lo stampa a schermo."""
    evento = {"ora": adesso(), "macchina": macchina, "tipo": tipo, **dettagli}
    eventi.insert_one(evento)
    print(f"[evento] {macchina}: {tipo} {dettagli}")


def gestisci_temperatura(macchina, testo):
    try:
        valore = float(testo)
    except ValueError:
        return  # messaggio non numerico: lo ignoriamo

    misure.insert_one({"ora": adesso(), "macchina": macchina, "temperatura": valore})

    # Allarme: inizia quando si supera la soglia, finisce quando si torna sotto
    if valore >= SOGLIA_ALLARME and macchina not in allarme_in_corso:
        allarme_in_corso[macchina] = {"inizio": adesso(), "massima": valore}
        salva_evento(macchina, "inizio_allarme", temperatura=valore, soglia=SOGLIA_ALLARME)
    elif macchina in allarme_in_corso:
        allarme = allarme_in_corso[macchina]
        allarme["massima"] = max(allarme["massima"], valore)
        if valore < SOGLIA_ALLARME:
            durata = (adesso() - allarme["inizio"]).total_seconds()
            salva_evento(macchina, "fine_allarme", durata_s=round(durata, 1),
                         temperatura_massima=allarme["massima"])
            del allarme_in_corso[macchina]


def gestisci_stato(macchina, stato):
    # Salviamo solo i cambiamenti: il broker rimanda lo stesso stato a ogni riconnessione (retain)
    if ultimo_stato.get(macchina) != stato:
        salva_evento(macchina, "stato", stato=stato, precedente=ultimo_stato.get(macchina))
        ultimo_stato[macchina] = stato


def gestisci_comando(macchina, comando):
    salva_evento(macchina, "comando", comando=comando)


def gestisci_rilevamento(postazione, testo):
    """Salva il messaggio JSON pubblicato dall'app YOLO."""
    try:
        dati = json.loads(testo)
    except ValueError:
        print(f"[rilevamenti] messaggio non valido da {postazione}")
        return
    documento = {
        "ora": adesso(),                          # ora di arrivo, misurata qui come per le misure
        "ora_visore": dati.get("ora"),            # ora scritta dal visore
        "postazione": postazione,
        "modalita": dati.get("modalita"),         # "visore" oppure "edge"
        "numero": dati.get("numero", 0),
        "oggetti": dati.get("oggetti", []),       # es. [{"classe": "person", "confidenza": 0.87}]
    }
    rilevamenti.insert_one(documento)
    classi = ", ".join(o.get("classe", "?") for o in documento["oggetti"]) or "nessun oggetto"
    print(f"[rilevamenti] {postazione} ({documento['modalita']}): {classi}")
    controlla_occupazione(postazione, documento["oggetti"], documento["ora"])


def controlla_occupazione(postazione, oggetti, ora):
    """Regola "area occupata troppo a lungo". Nel campo "macchina" di "eventi" va la postazione."""
    persona = any(o.get("classe") == CLASSE_PERSONA for o in oggetti)
    stato = occupazione.get(postazione)

    if persona:
        if stato is None:
            # Prima persona vista: inizia l'occupazione
            occupazione[postazione] = {"inizio": ora, "ultimo_visto": ora, "lunga": False}
            salva_evento(postazione, "inizio_occupazione")
            return
        stato["ultimo_visto"] = ora
        durata = (ora - stato["inizio"]).total_seconds()
        if durata >= SOGLIA_OCCUPAZIONE_S and not stato["lunga"]:
            # Superata la soglia: l'evento si scrive una sola volta per occupazione
            stato["lunga"] = True
            salva_evento(postazione, "occupazione_lunga", durata_s=round(durata, 1),
                         soglia_s=SOGLIA_OCCUPAZIONE_S)
    elif stato is not None:
        # Nessuna persona: l'area è libera solo se è così da almeno TOLLERANZA_S secondi
        if (ora - stato["ultimo_visto"]).total_seconds() >= TOLLERANZA_S:
            durata = (stato["ultimo_visto"] - stato["inizio"]).total_seconds()
            salva_evento(postazione, "fine_occupazione", durata_s=round(durata, 1),
                         lunga=stato["lunga"])
            del occupazione[postazione]


# --- Funzioni chiamate da MQTT ---
def quando_connesso(client, userdata, flags, codice, proprieta):
    print(f"Connesso al broker {BROKER}:{PORTA} (codice {codice})")
    # L'iscrizione va fatta qui: così viene rifatta anche dopo una riconnessione
    for topic in TOPIC:
        client.subscribe(topic)


def quando_arriva_messaggio(client, userdata, messaggio):
    # Il topic è del tipo "unirc-diies-xr/macchina1/temperatura"
    parti = messaggio.topic.split("/")
    if len(parti) != 3:
        return
    _, macchina, tipo = parti
    testo = messaggio.payload.decode("utf-8", errors="ignore")

    # Rilevamenti di YOLO: il topic è "unirc-diies-xr/rilevamenti/<postazione>"
    if macchina == "rilevamenti":
        gestisci_rilevamento(tipo, testo)
        return

    if tipo == "temperatura":
        gestisci_temperatura(macchina, testo)
    elif tipo == "stato":
        gestisci_stato(macchina, testo)
    elif tipo == "comando":
        gestisci_comando(macchina, testo)


client = mqtt.Client(mqtt.CallbackAPIVersion.VERSION2, client_id="ponte-mongodb")
client.on_connect = quando_connesso
client.on_message = quando_arriva_messaggio

print(f"Collegamento a {BROKER}:{PORTA}, salvataggio in MongoDB ({NOME_DB})...")
client.connect(BROKER, PORTA)
try:
    client.loop_forever()   # resta in ascolto; se la connessione cade, si ricollega da solo
except KeyboardInterrupt:
    print("Ponte fermato.")
