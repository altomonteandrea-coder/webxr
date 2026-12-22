# server_yolo.py - server edge per l'offloading di YOLO (PC del laboratorio)
#
# Il visore invia un fotogramma JPEG con una richiesta HTTP POST a /rileva.
# Il server esegue YOLO e risponde con un JSON: riquadri, classi e tempi.
#
# Installazione (una volta sola):
#   pip install --user ultralytics
# Avvio:
#   python server_yolo.py          (GPU se c'e', nessun ritardo)
#   python server_yolo.py 150      (rete simulata piu' lenta: +150 ms per richiesta)
#   python server_yolo.py cpu      (forza la CPU, per il confronto CPU contro GPU)
#   python server_yolo.py cpu 150  (si possono combinare)
# Prova dal PC stesso (con un'immagine qualsiasi):
#   curl -X POST --data-binary @prova.jpg http://localhost:8085/rileva

import json
import sys
import time
from http.server import BaseHTTPRequestHandler, HTTPServer

import cv2
import numpy as np
import torch
from ultralytics import YOLO

PORTA = 8085
MODELLO = "yolov8n.pt"   # al primo avvio viene scaricato da solo
SOGLIA = 0.5             # confidenza minima: con 0.3 comparivano falsi positivi (microwave, oven, refrigerator)
SALVA_ULTIMO = True      # salva l'ultimo fotogramma ricevuto, per controllarlo

# Ritardo artificiale in millisecondi (primo argomento): simula una rete lenta.
# Viene aggiunto DOPO la misura del server, quindi il visore lo vede come tempo di rete.
numeri = [a for a in sys.argv[1:] if a.isdigit()]
RITARDO_MS = int(numeri[0]) if numeri else 0

# Dispositivo: GPU NVIDIA se disponibile, a meno che si scriva "cpu" all'avvio
if "cpu" in sys.argv[1:] or not torch.cuda.is_available():
    DISPOSITIVO = "cpu"
else:
    DISPOSITIVO = 0   # prima GPU

modello = YOLO(MODELLO)

# Riscaldamento: la prima inferenza e' molto piu' lenta (circa 2 s),
# quindi la facciamo subito su un'immagine vuota, prima che arrivi il visore
modello(np.zeros((640, 640, 3), np.uint8), device=DISPOSITIVO, verbose=False)
print(f"Modello {MODELLO} caricato e pronto. Server in ascolto sulla porta {PORTA}")
print(f"Ritardo di rete simulato: {RITARDO_MS} ms")
nome_dispositivo = torch.cuda.get_device_name(0) if DISPOSITIVO == 0 else "CPU"
print(f"YOLO gira su: {nome_dispositivo}")


class Gestore(BaseHTTPRequestHandler):

    def do_GET(self):
        # Serve solo per controllare dal browser del visore che il server sia raggiungibile
        self.rispondi({"stato": "ok", "modello": MODELLO})

    def do_POST(self):
        if self.path != "/rileva":
            self.send_error(404)
            return

        t_arrivo = time.perf_counter()

        # 1. Legge il JPEG inviato dal visore
        lunghezza = int(self.headers.get("Content-Length", 0))
        dati = self.rfile.read(lunghezza)

        # 2. Decodifica il JPEG in un'immagine
        immagine = cv2.imdecode(np.frombuffer(dati, np.uint8), cv2.IMREAD_COLOR)
        if immagine is None:
            self.send_error(400, "Immagine non valida")
            return
        altezza, larghezza = immagine.shape[:2]
        if SALVA_ULTIMO:
            with open("ultimo_fotogramma.jpg", "wb") as f:
                f.write(dati)

        # 3. Esegue YOLO e misura il tempo di inferenza
        t_inizio = time.perf_counter()
        risultato = modello(immagine, conf=SOGLIA, device=DISPOSITIVO, verbose=False)[0]
        ms_inferenza = (time.perf_counter() - t_inizio) * 1000

        # 4. Prepara i riquadri in coordinate normalizzate (0-1),
        #    cosi' il visore non deve conoscere la risoluzione
        oggetti = []
        for riquadro in risultato.boxes:
            x1, y1, x2, y2 = riquadro.xyxy[0].tolist()
            oggetti.append({
                "id": int(riquadro.cls),   # numero della classe COCO (0 = person)
                "classe": modello.names[int(riquadro.cls)],
                "confidenza": round(float(riquadro.conf), 3),
                "x": round(x1 / larghezza, 4),
                "y": round(y1 / altezza, 4),
                "w": round((x2 - x1) / larghezza, 4),
                "h": round((y2 - y1) / altezza, 4),
            })

        ms_server = (time.perf_counter() - t_arrivo) * 1000

        # Rete lenta simulata: si aspetta prima di rispondere
        if RITARDO_MS > 0:
            time.sleep(RITARDO_MS / 1000)

        self.rispondi({
            "oggetti": oggetti,
            "ms_inferenza": round(ms_inferenza, 1),   # solo YOLO
            "ms_server": round(ms_server, 1),         # decodifica + YOLO + preparazione
            "byte_ricevuti": lunghezza,
            "ritardo_ms": RITARDO_MS,
            "dispositivo": nome_dispositivo,
        })
        print(f"{lunghezza} byte, {len(oggetti)} oggetti, "
              f"inferenza {ms_inferenza:.1f} ms, server {ms_server:.1f} ms, ritardo {RITARDO_MS} ms")

    def rispondi(self, contenuto):
        corpo = json.dumps(contenuto).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(corpo)))
        self.end_headers()
        self.wfile.write(corpo)

    def log_message(self, formato, *argomenti):
        pass  # niente log automatico per ogni richiesta, stampiamo il nostro


# 0.0.0.0 = accetta connessioni da tutta la rete, non solo dal PC stesso
HTTPServer(("0.0.0.0", PORTA), Gestore).serve_forever()
