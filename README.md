# Realtà mista + IoT per la smart factory su Meta Quest 3

*English summary: mixed reality prototypes for a smart factory on Meta Quest 3. A native Unity app recognises a QR code on a real object, asks the user for confirmation and anchors a virtual panel above it (spatial anchors). The panel shows live data from the matching machine and sends on/off commands over MQTT, with the command round-trip latency measured. Earlier WebXR prototypes run in the headset browser. A second app runs YOLO object detection directly on the headset. A benchmark shows that running the model on the CPU keeps the app at 72 FPS (about 240 ms per inference), while the GPU drops it to 27 FPS (406 ms). With edge offloading, each frame is sent as a JPEG to a YOLO server on a lab PC over the local Wi-Fi: inference time drops from about 222 ms to 137 ms (−38%) and detections per second rise from 4.2 to 6.8, with the app still around 70 FPS. The whole architecture runs inside the lab: a local Mosquitto broker and a Python bridge that stores measurements, commands and temperature alarms in MongoDB. Next steps: YOLO detections over MQTT and anomaly detection on machine data.*

Prototipi per il tirocinio e la tesi di laurea magistrale in Ingegneria Informatica e dei Sistemi per le Telecomunicazioni (DIIES, Università Mediterranea di Reggio Calabria): visori XR, IoT e virtual object in un contesto di smart factory.

L'idea: un pannello in realtà mista, ancorato a una macchina reale, mostra i suoi dati ricevuti via MQTT e permette di comandarla (digital twin).

Il progetto ha due parti:

1. **WebXR** (prima fase): prototipi nel browser del visore, provati anche con un emulatore sul PC.
2. **Unity** (parte principale): app nativa per Meta Quest 3. Il visore riconosce un **QR code** sull'oggetto reale (ad es. `scrivania1`), chiede conferma all'utente e ancora sopra il QR il pannello della macchina corrispondente, con dati e comandi via MQTT.

## Parte Unity (Meta Quest 3)

Ambiente: Unity 6000.0.53f1 (Android, IL2CPP, ARM64), Meta XR Core SDK e Meta MR Utility Kit 201, MQTTnet 4.3.7, Horizon OS v210.

| File | Cosa fa |
| --- | --- |
| `unity/QrAncoraggio.cs` | Riceve i QR riconosciuti da MRUK, aspetta che siano tracciati, chiede conferma ("Vuoi ancorare qui il pannello di Scrivania 1?"), crea il pannello con il nome e la macchina del QR e lo fissa con una spatial anchor. Pulsante X per rimuoverlo; il grilletto comanda solo il pannello puntato. Ricorda i QR confermati (persistenza) e mostra una scritta guida che dice all'utente cosa fare e cosa sta succedendo |
| `unity/PannelloMqtt.cs` | Pannello del virtual object: si collega via MQTT ai topic della sua macchina, mostra temperatura e stato, invia i comandi ON/OFF e misura la latenza della conferma |
| `unity/PosaSuSuperficie.cs` | Posa libera del pannello sulle superfici reali della stanza (tavolo, parete, pavimento) riconosciute da MRUK; nella versione con QR resta disattivato |
| `unity/app-yolo/` | App YOLO: menu iniziale (`SceltaModalita.cs`, `TornaAlMenu.cs`), benchmark (`MisuraPrestazioni.cs`), offloading edge (`OffloadingEdge.cs`) e `SentisInferenceRunManager.cs` del sample con le modifiche per benchmark e offloading |
| `edge/server_yolo.py` | Server YOLO sul PC del laboratorio per l'offloading edge |
| `qr/` | QR code di prova (`scrivania1`, `scrivania2`) in PDF e lo script Python che li genera |

Flusso: scritta guida → QR inquadrato → QR agganciato → domanda (grilletto = sì, B = no) → pannello ancorato con i dati MQTT → rimozione puntando la X e premendo il grilletto. Alla riapertura dell'app i pannelli confermati ricompaiono da soli sul loro QR: la persistenza si basa sull'identità del QR (salvata in `PlayerPrefs`) e non sulla posizione.

Il QR decide anche quale macchina mostrare: `scrivania1` → topic `unirc-diies-xr/macchina1/...`, `scrivania2` → `unirc-diies-xr/macchina2/...`. Per simulare la seconda macchina: `macchina.html?id=2`.

### Configurazione necessaria (nota per riprodurlo)

- MRUK: *Scene Settings → Tracker Configuration → QR Code Tracking Enabled*.
- OVRManager: Scene Support *Required*, permesso *Scene* all'avvio, *Experimental Features Enabled*.
- Manifest (`Assets/Plugins/Android/AndroidManifest.xml`), righe aggiunte a mano: `android.permission.INTERNET` e `<uses-feature android:name="com.oculus.experimental.enabled" android:required="true" />`. Lo strumento di Meta per il manifest toglie INTERNET.
- Sul visore, a ogni riavvio: `adb shell setprop debug.oculus.experimentalEnabled 1`.
- Con QR grandi (18 cm) e a 20–40 cm il QR viene agganciato in circa 1 s.

Debug utile: `adb logcat | findstr /i "Fiducial QRCode [QR]"` mostra in diretta il riconoscimento dei QR e i messaggi dell'app.

### Object detection con YOLO sul visore

App separata basata sul sample ufficiale di Meta [Unity-PassthroughCameraApiSamples](https://github.com/oculus-samples/Unity-PassthroughCameraApiSamples) (scena MultiObjectDetection, YOLOv9 con Unity Inference Engine): il modello gira localmente sul Quest 3 e disegna i riquadri sugli oggetti riconosciuti.

- **Correzione al sample**: i riquadri comparivano e sparivano dopo pochi secondi. Il sample disegna i riquadri solo se esiste una spatial anchor e prova a salvarla in modo permanente; per le app non pubblicate sullo Store il salvataggio fallisce (`FailurePermissionInsufficient`) e il sample cancellava e ricreava l'ancora in ciclo. Modificato `DetectionManager.cs` per non cancellarla: l'ancora resta valida per la sessione e YOLO è stabile.
- **Perché due app**: unendo QR e YOLO nello stesso progetto (base: sample di Meta) il riconoscimento dei QR non si attivava, mentre nel progetto QR funziona sullo stesso visore. Verificati e allineati: versioni di Core SDK e MRUK (201), sistema XR (OpenXR), target Horizon OS SDK, manifest, permessi, accesso alla telecamera e impostazioni di MRUK. Le due funzioni restano quindi due applicazioni distinte.
- **Benchmark** (`MisuraPrestazioni.cs`): mostra nel visore FPS, tempo di inferenza, inferenze al secondo e oggetti riconosciuti, e scrive una misura al secondo nel log (`adb logcat`). Il tempo di inferenza è misurato in `SentisInferenceRunManager.RunInference()` del sample. Prove da circa 60 s sugli stessi oggetti (YOLOv9, IoU 0,4, Score 0,3):

| Backend sul Quest 3 | FPS medio | Inferenza media | Inferenze/s |
|---|---|---|---|
| CPU | 71,6 | 240 ms | 3,8 |
| GPU Compute | 27,3 | 406 ms | 2,5 |

  Sul Quest 3 la CPU è la scelta migliore: con la GPU il modello contende la scheda grafica a passthrough e rendering, gli FPS crollano e l'immagine diventa sgranata.

### Offloading edge di YOLO

Oltre a eseguire YOLO sul visore, l'app può inviare ogni fotogramma a un server sul PC del laboratorio (stessa rete Wi-Fi) e ricevere indietro i riquadri.

| File | Cosa fa |
| --- | --- |
| `edge/server_yolo.py` | Server Python (Ultralytics YOLOv8n, porta 8085): riceve un JPEG con una richiesta HTTP POST su `/rileva` e risponde con un JSON con i riquadri (coordinate normalizzate 0–1, numero e nome della classe COCO, confidenza) e i tempi di elaborazione. All'avvio esegue un'inferenza a vuoto, perché la prima è molto più lenta (circa 2 s contro 75 ms). Salva l'ultimo fotogramma ricevuto per controllarlo |
| `unity/app-yolo/OffloadingEdge.cs` | Ridimensiona il fotogramma della telecamera a 640×640, lo comprime in JPEG (qualità 75), lo invia al server e converte i riquadri nel formato del sample, che li disegna come prima. Se il server non risponde entro 500 ms, quel fotogramma viene elaborato sul visore (fallback). Con la casella **Attivo** nell'Inspector si passa da offloading a visore. Nel log scrive `[Edge] totale;codifica;rete;server;inferenza;byte;oggetti` |
| `unity/app-yolo/SentisInferenceRunManager.cs` | Script del sample con le modifiche della tesi: cronometro per il benchmark e blocco che prova prima il server |
| `unity/app-yolo/MisuraPrestazioni.cs` (v4) | La misura parte dalla prima inferenza e ogni riga indica la modalità (`edge` o `visore`); la riga FINALE riporta la percentuale di inferenze fatte sul server |

Avvio del server sul PC: `pip install --user ultralytics`, poi `python server_yolo.py`. In Unity: *Player Settings → Allow downloads over HTTP = Always allowed* (altrimenti Android blocca le richieste `http://`).

**Primo confronto** (prove da 60 s):

| | Offloading edge | YOLO sul visore (CPU) |
|---|---|---|
| FPS dell'app | 69,7 | 71,6 |
| Tempo per inferenza | 137,1 ms | 221,9 ms |
| Inferenze al secondo | 6,84 | 4,23 |

Con l'offloading ogni inferenza richiede il 38% di tempo in meno e il ritmo di riconoscimento sale del 62%, mentre la fluidità dell'app resta quasi invariata. Per ogni fotogramma: codifica JPEG circa 12 ms, rete andata e ritorno circa 5–25 ms, server circa 90 ms, JPEG da 30–50 KB.

Limiti di questa prima prova: i modelli sono diversi (YOLOv9 del sample sul visore, YOLOv8n sul server) e le due prove non sono state fatte sulla stessa scena; vanno ripetute nella stessa posizione. Prossime prove: qualità JPEG 50, 75 e 90.

**Server su GPU.** Sul PC del laboratorio (NVIDIA RTX 5090) il server gira in un ambiente Python separato (`edge/venv`, PyTorch con CUDA): l'inferenza scende da circa 72 ms (CPU) a circa 7 ms. Opzioni di avvio: `python server_yolo.py cpu` forza il processore, `python server_yolo.py 150` aggiunge 150 ms di rete simulata (per provare la strategia adattiva dell'offloading). Soglia di confidenza del server 0,5: con 0,3 comparivano falsi positivi (microonde, forno, frigorifero).

### Rilevamenti di YOLO su MQTT e regola "area occupata"

Quello che YOLO vede finisce nello stesso broker e nello stesso database dei pannelli dell'app QR, collegato dall'ID della postazione (lo stesso del QR, es. `scrivania1`):

```
visore (YOLO, sul visore o sul server edge) ──► Mosquitto ──► ponte_mongodb.py ──► MongoDB: rilevamenti, eventi
```

| File | Cosa fa |
| --- | --- |
| `unity/app-yolo/PubblicaRilevamenti.cs` | Una volta al secondo pubblica l'ultimo risultato di YOLO sul topic `unirc-diies-xr/rilevamenti/<postazione>`: postazione, modalità (`visore` o `edge`), ora, numero di oggetti e per ognuno classe e confidenza. Pubblica anche "nessun oggetto". Riconnessione automatica al broker ogni 5 s |
| `unity/app-yolo/SentisInferenceRunManager.cs` | Conserva la confidenza di ogni oggetto dopo la Non-Max Suppression e passa il risultato a `PubblicaRilevamenti` |
| `ponte/ponte_mongodb.py` | Salva ogni messaggio nella collection `rilevamenti` e applica la regola "area occupata troppo a lungo" |

**Regola "area occupata troppo a lungo"** (nel ponte, quindi attiva anche se nessuno guarda il visore): quando compare una persona scrive in `eventi` `inizio_occupazione`; oltre 60 s (`SOGLIA_OCCUPAZIONE_S`) scrive una sola volta `occupazione_lunga`; quando la persona se ne va scrive `fine_occupazione` con la durata. Nei dati reali la classe *person* "lampeggia" (assente per 1–2 s anche con la persona presente), quindi l'area diventa libera solo dopo 5 s di fila senza persone (`TOLLERANZA_S`): senza questa tolleranza ogni buco creerebbe un'occupazione falsa.

## Architettura locale: broker MQTT e storico dei dati

Su indicazione del relatore tutta l'architettura gira all'interno del laboratorio, senza servizi cloud:

```
macchine.html ──► Mosquitto (PC del laboratorio, porte 1884 / 9002) ──► ponte_mongodb.py ──► MongoDB
                          ▲
visore (pannelli) ────────┘
```

| File | Cosa fa |
| --- | --- |
| `mosquitto/lab.conf` | Configurazione del broker: porta 1884 (MQTT su TCP, per visore e ponte) e 9002 (WebSocket, per il browser). Le porte standard 1883/9001 sono occupate dal servizio Mosquitto di Windows, che senza permessi di amministratore non si può fermare |
| `macchine.html` | Macchina 1 e Macchina 2 simulate nella stessa pagina: ricevono i comandi, pubblicano stato e temperatura, hanno un interruttore locale |
| `ponte/ponte_mongodb.py` | Script ponte: si iscrive ai topic di tutte le macchine e salva in MongoDB le misure (time-series collection `misure`) e gli eventi (`eventi`: cambi di stato, comandi, inizio e fine degli allarmi sopra 32 °C, con durata e temperatura massima) |
| `avvia_tutto.bat` | Avvia con un doppio clic Mosquitto, MongoDB, il ponte e le macchine simulate |

Requisiti sul PC: Mosquitto, MongoDB Community Server (avviato a mano con `mongod --dbpath`, senza servizio) e MongoDB Compass per consultare i dati, Python con `pip install --user paho-mqtt pymongo`.
Nell'app QR, sull'oggetto **Posa**, i campi **Broker Mqtt** e **Porta Mqtt** vanno impostati con l'indirizzo IPv4 del PC e la porta 1884. Visore e PC devono essere sulla stessa rete.

Nel pannello del visore (`PannelloMqtt.cs` v3): riconnessione automatica al broker, latenza comando → conferma (ultima, media, min, max, scritta anche nel log come `[Latenza] macchina;broker;ms`), allarme sopra soglia, timeout del comando, vibrazione alla conferma, sfondo che si adatta al testo. La X per rimuovere un pannello si punta col raggio e si preme con **A**.

## Parte WebXR

### File

| File | Cosa fa |
| --- | --- |
| `index.html` | Esperimenti 1 e 2: un cubo posato su una superficie reale con hit-test e anchor persistente |
| `esperimento3.html` | Pannello "Macchina 1" ancorato che mostra la temperatura ricevuta via MQTT (digital shadow) |
| `sensore.html` | Sensore simulato per l'esperimento 3: pubblica una temperatura casuale ogni 2 secondi |
| `esperimento4.html` | Pannello che mostra temperatura e stato della macchina e la accende/spegne (digital twin) |
| `macchina.html` | Macchina simulata (versione precedente, una per scheda, sul broker pubblico): riceve i comandi ON/OFF e conferma il suo stato. Con `?id=2` simula la macchina 2. Ora si usa `macchine.html` |

### Tecnologie

- WebXR (sessione `immersive-ar`, hit-test, anchor) nel Meta Quest Browser
- three.js 0.170 e mqtt.js 5, caricati da CDN: nessuna installazione
- MQTT su WebSocket (per i test: broker pubblico `test.mosquitto.org`, porta 8081)

Topic MQTT:

- `unirc-diies-xr/macchina1/temperatura`: temperatura in °C
- `unirc-diies-xr/macchina1/comando`: comandi `ON` / `OFF`
- `unirc-diies-xr/macchina1/stato`: stato confermato dalla macchina (retain)

Il broker pubblico va usato solo con dati finti. Per passare a un broker locale basta cambiare la costante `BROKER` in cima ai file.

### Come avviarlo

Nella cartella dei file:

```
python -m http.server 8080
```

#### Sul PC, con l'emulatore

1. Installa in Chrome l'estensione **Immersive Web Emulator** e attivala per `localhost` dall'icona dell'estensione.
2. Apri `http://localhost:8080/macchina.html` in una scheda e `http://localhost:8080/esperimento4.html` in un'altra; ricarica dopo aver attivato l'emulatore.
3. START AR. Barra spaziatrice (o Q) = posa il pannello, tasto C = accendi/spegni.

#### Sul Meta Quest 3

1. Modalità sviluppatore attiva e visore collegato via USB.
2. `adb devices` per verificare il collegamento, poi `adb reverse tcp:8080 tcp:8080`.
3. Nel Quest Browser apri `http://localhost:8080/esperimento4.html`.
4. Grilletto = posa il pannello, grip = accendi/spegni.

La macchina simulata (`macchina.html`) può restare aperta nel Chrome del PC.

### Note tecniche

- `createAnchor()` va chiamato dentro il callback del frame che ha prodotto il risultato dell'hit-test: dopo un `await` il frame non è più valido (`InvalidStateError`).
- Il pannello cambia stato solo quando la macchina lo conferma sul topic `stato`: mostra lo stato reale, non quello richiesto.
- La persistenza degli anchor tra sessioni non è verificabile nell'emulatore: va provata sul visore.
