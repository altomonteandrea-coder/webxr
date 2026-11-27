# Esperimenti WebXR + IoT su Meta Quest

Prototipi per il tirocinio e la tesi di laurea magistrale in Ingegneria Informatica (DIIES, Università Mediterranea di Reggio Calabria): visori XR, IoT e virtual object in un contesto di smart factory.

L'idea: un pannello in realtà mista, ancorato a una superficie reale, mostra i dati di una macchina ricevuti via MQTT e permette di comandarla (digital twin).

## File

| File | Cosa fa |
| --- | --- |
| `index.html` | Esperimenti 1 e 2: un cubo posato su una superficie reale con hit-test e anchor persistente |
| `esperimento3.html` | Pannello "Macchina 1" ancorato che mostra la temperatura ricevuta via MQTT (digital shadow) |
| `sensore.html` | Sensore simulato per l'esperimento 3: pubblica una temperatura casuale ogni 2 secondi |
| `esperimento4.html` | Pannello che mostra temperatura e stato della macchina e la accende/spegne (digital twin) |
| `macchina.html` | Macchina simulata per l'esperimento 4: riceve i comandi ON/OFF e conferma il suo stato |

## Tecnologie

- WebXR (sessione `immersive-ar`, hit-test, anchor) nel Meta Quest Browser
- three.js 0.170 e mqtt.js 5, caricati da CDN: nessuna installazione
- MQTT su WebSocket (per i test: broker pubblico `test.mosquitto.org`, porta 8081)

Topic MQTT:

- `unirc-diies-xr/macchina1/temperatura`: temperatura in °C
- `unirc-diies-xr/macchina1/comando`: comandi `ON` / `OFF`
- `unirc-diies-xr/macchina1/stato`: stato confermato dalla macchina (retain)

Il broker pubblico va usato solo con dati finti. Per passare a un broker locale basta cambiare la costante `BROKER` in cima ai file.

## Come avviarlo

Nella cartella dei file:

```
python -m http.server 8080
```

### Sul PC, con l'emulatore

1. Installa in Chrome l'estensione **Immersive Web Emulator** e attivala per `localhost` dall'icona dell'estensione.
2. Apri `http://localhost:8080/macchina.html` in una scheda e `http://localhost:8080/esperimento4.html` in un'altra; ricarica dopo aver attivato l'emulatore.
3. START AR. Barra spaziatrice (o Q) = posa il pannello, tasto C = accendi/spegni.

### Sul Meta Quest 3

1. Modalità sviluppatore attiva e visore collegato via USB.
2. `adb devices` per verificare il collegamento, poi `adb reverse tcp:8080 tcp:8080`.
3. Nel Quest Browser apri `http://localhost:8080/esperimento4.html`.
4. Grilletto = posa il pannello, grip = accendi/spegni.

La macchina simulata (`macchina.html`) può restare aperta nel Chrome del PC.

## Note tecniche

- `createAnchor()` va chiamato dentro il callback del frame che ha prodotto il risultato dell'hit-test: dopo un `await` il frame non è più valido (`InvalidStateError`).
- Il pannello cambia stato solo quando la macchina lo conferma sul topic `stato`: mostra lo stato reale, non quello richiesto.
- La persistenza degli anchor tra sessioni non è verificabile nell'emulatore: va provata sul visore.
