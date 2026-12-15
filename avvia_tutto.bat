@echo off
rem Avvia l'architettura locale della smart factory con un doppio clic:
rem   1. broker MQTT Mosquitto (porte 1884 e 9002, vedi mosquitto\lab.conf)
rem   2. database MongoDB (dati nella cartella mongodb-dati)
rem   3. script ponte MQTT -> MongoDB
rem   4. macchine simulate nel browser
rem Va tenuto nella cartella del progetto (esperimento-webxr_Altom). %~dp0 e' la cartella di questo file.
rem Per spegnere tutto: chiudi le tre finestre e la scheda del browser.

if not exist "%~dp0mongodb-dati" mkdir "%~dp0mongodb-dati"

echo Avvio di Mosquitto...
start "Mosquitto" "C:\Program Files\mosquitto\mosquitto.exe" -c "%~dp0mosquitto\lab.conf" -v

echo Avvio di MongoDB...
start "MongoDB" "C:\Program Files\MongoDB\Server\9.0\bin\mongod.exe" --dbpath "%~dp0mongodb-dati"

rem Qualche secondo di attesa, cosi' broker e database sono pronti prima del ponte
timeout /t 5 /nobreak >nul

echo Avvio dello script ponte...
start "Ponte MQTT-MongoDB" cmd /k "cd /d %~dp0ponte && python ponte_mongodb.py"

echo Apertura delle macchine simulate...
start "" "%~dp0macchine.html"

echo.
echo Fatto. Restano aperte tre finestre: Mosquitto, MongoDB e Ponte.
echo Per vedere i dati: MongoDB Compass, connessione mongodb://localhost:27017, database smart_factory.
pause
