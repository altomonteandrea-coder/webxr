# server_yolo.py - server edge per l'offloading di YOLO (PC del laboratorio)
#
# Il visore invia un fotogramma JPEG con una richiesta HTTP POST a /rileva.
# Il server esegue YOLO e risponde con un JSON: riquadri, classi e tempi.
#
# Installazione (una volta sola):
#   pip install --user ultralytics
# Avvio:
#   python server_yolo.py
# Prova dal PC stesso (con un'immagine qualsiasi):
#   curl -X POST --data-binary @prova.jpg http://localhost:8085/rileva

import json
import time
from http.server import BaseHTTPRequestHandler, HTTPServer

import cv2
import numpy as np
from ultralytics import YOLO

PORTA = 8085
MODELLO = "yolov8n.pt"   # al primo avvio viene scaricato da solo
SOGLIA = 0.3             # confidenza minima, come nel visore (Score Threshold 0.3)
SALVA_ULTIMO = True      # salva l'ultimo fotogramma ricevuto, per controllarlo

modello = YOLO(MODELLO)

# Riscaldamento: la prima inferenza e' molto piu' lenta (circa 2 s),
# quindi la facciamo subito su un'immagine vuota, prima che arrivi il visore
modello(np.zeros((640, 640, 3), np.uint8), verbose=False)
print(f"Modello {MODELLO} caricato e pronto. Server in ascolto sulla porta {PORTA}")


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
        risultato = modello(immagine, conf=SOGLIA, verbose=False)[0]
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

        self.rispondi({
            "oggetti": oggetti,
            "ms_inferenza": round(ms_inferenza, 1),   # solo YOLO
            "ms_server": round(ms_server, 1),         # decodifica + YOLO + preparazione
            "byte_ricevuti": lunghezza,
        })
        print(f"{lunghezza} byte, {len(oggetti)} oggetti, "
              f"inferenza {ms_inferenza:.1f} ms, server {ms_server:.1f} ms")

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
