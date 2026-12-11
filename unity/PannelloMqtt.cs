// Esperimenti 3 e 4 in Unity: pannello di una macchina (di default "Macchina 1") che mostra temperatura e stato via MQTT,
// e invia il comando ON/OFF con il grilletto del controller destro (digital twin).
// Stessi topic del WebXR, quindi funziona con macchina.html e sensore.html aperte nel browser.
// Richiede MQTTnet 4.3.7 (MQTTnet.dll in Assets/Plugins) e TextMeshPro.

using System.Threading.Tasks;
using MQTTnet;
using MQTTnet.Client;
using TMPro;
using UnityEngine;

public class PannelloMqtt : MonoBehaviour
{
    // --- Configurazione (uguale alle pagine WebXR) ---
    // Il broker pubblico accetta anche MQTT "normale" su TCP, porta 1883:
    // i messaggi sono gli stessi che le pagine web ricevono via WebSocket.
    public string broker = "test.mosquitto.org";
    public int porta = 1883;

    // Quale macchina mostra questo pannello: QrAncoraggio lo imposta in base al QR
    // (scrivania1 -> macchina1, scrivania2 -> macchina2). I topic vengono costruiti in Start().
    public string idMacchina = "macchina1";

    // true: il pannello ascolta da solo il grilletto (come nei primi esperimenti).
    // QrAncoraggio lo mette a false: lì il grilletto comanda solo il pannello puntato col raggio.
    public bool grillettoDiretto = true;

    // Ultimo esito del comando, mostrato sul pannello (es. "Comando ON inviato")
    string esitoComando = "";
    string TOPIC_TEMP, TOPIC_STATO, TOPIC_CMD;

    // Il testo 3D da aggiornare (trascinalo qui dall'Inspector)
    public TextMeshPro testo;

    // Nome mostrato in cima al pannello. QrAncoraggio lo sostituisce con il nome letto dal QR
    // (es. "Scrivania 1"); se il pannello non nasce da un QR resta "Macchina 1".
    public string nome = "Macchina 1";

    IMqttClient client;

    // Con "Follow Hand" il blocco anchor tiene una copia del pannello attaccata al controller.
    // Quella copia non ha OVRSpatialAnchor: la riconosco e la lascio solo come anteprima,
    // senza connessione MQTT e senza comandi.
    bool anteprima = false;

    // I messaggi MQTT arrivano su un altro thread: qui salvo solo i valori,
    // e il testo lo aggiorno in Update(), che gira sul thread principale di Unity.
    string statoMqtt = "connessione...";
    string temperatura = "--";
    string statoMacchina = "?";
    bool daAggiornare = true;

    // Misura della latenza: dal comando alla conferma della macchina
    readonly System.Diagnostics.Stopwatch cronometro = new System.Diagnostics.Stopwatch();
    string comandoAtteso = null;
    string ultimaLatenza = "--";

    // Istante dell'ultimo messaggio ricevuto, per l'avviso "nessun dato da 10 s"
    System.DateTime ultimoMessaggio = System.DateTime.MinValue;
    bool datiVecchi = false;

    async void Start()
    {
        // Topic della macchina scelta (es. unirc-diies-xr/macchina2/temperatura)
        TOPIC_TEMP  = "unirc-diies-xr/" + idMacchina + "/temperatura";
        TOPIC_STATO = "unirc-diies-xr/" + idMacchina + "/stato";
        TOPIC_CMD   = "unirc-diies-xr/" + idMacchina + "/comando";

        if (GetComponent<OVRSpatialAnchor>() == null)
        {
            anteprima = true;
            if (testo != null) testo.text = "<b>" + nome + "</b>\n<size=60%>Anteprima: premi A per posare</size>";
            Debug.Log("PannelloMqtt: anteprima, nessuna connessione MQTT");
            return;
        }

        client = new MqttFactory().CreateMqttClient();

        client.ApplicationMessageReceivedAsync += e =>
        {
            string topic = e.ApplicationMessage.Topic;
            string valore = e.ApplicationMessage.ConvertPayloadToString();
            ultimoMessaggio = System.DateTime.UtcNow;
            if (topic == TOPIC_TEMP) temperatura = valore;
            if (topic == TOPIC_STATO)
            {
                statoMacchina = valore;
                // Se è la conferma del comando inviato, calcolo il tempo di andata e ritorno
                if (valore == comandoAtteso)
                {
                    ultimaLatenza = cronometro.ElapsedMilliseconds + " ms";
                    Debug.Log("Latenza: " + ultimaLatenza);
                    comandoAtteso = null;
                    esitoComando = "Confermato dalla macchina";
                }
            }
            daAggiornare = true;
            return Task.CompletedTask;
        };

        client.DisconnectedAsync += e =>
        {
            statoMqtt = "disconnesso";
            daAggiornare = true;
            return Task.CompletedTask;
        };

        try
        {
            var opzioni = new MqttClientOptionsBuilder()
                .WithTcpServer(broker, porta)
                .Build();
            await client.ConnectAsync(opzioni);

            var iscrizioni = new MqttFactory().CreateSubscribeOptionsBuilder()
                .WithTopicFilter(f => f.WithTopic(TOPIC_TEMP))
                .WithTopicFilter(f => f.WithTopic(TOPIC_STATO))
                .Build();
            await client.SubscribeAsync(iscrizioni);

            statoMqtt = "connesso";
            Debug.Log("MQTT connesso a " + broker);
        }
        catch (System.Exception ex)
        {
            statoMqtt = "errore";
            Debug.LogError("MQTT: connessione fallita: " + ex.Message);
        }
        daAggiornare = true;
    }

    void Update()
    {
        if (anteprima) return;

        // Grilletto del controller destro (tasto T nel Meta XR Simulator): accende / spegne.
        // RawButton.RIndexTrigger indica proprio il grilletto destro, senza ambiguità di mappatura.
        if (grillettoDiretto && OVRInput.GetDown(OVRInput.RawButton.RIndexTrigger))
            InviaComando();

        // Se non arrivano messaggi da più di 10 s, ridisegno il pannello con l'avviso
        bool vecchi = ultimoMessaggio != System.DateTime.MinValue
                   && (System.DateTime.UtcNow - ultimoMessaggio).TotalSeconds > 10;
        if (vecchi != datiVecchi) { datiVecchi = vecchi; daAggiornare = true; }

        if (!daAggiornare || testo == null) return;
        daAggiornare = false;

        string stato = statoMacchina == "ON" ? "<color=#16a34a>ACCESA</color>"
                     : statoMacchina == "OFF" ? "<color=#dc2626>SPENTA</color>"
                     : statoMacchina == "OFFLINE" ? "<color=#64748b>MACCHINA OFFLINE</color>"
                     : "<color=#64748b>STATO SCONOSCIUTO</color>";

        testo.text = "<b>" + nome + "</b>\n"
                   + "<size=150%><color=" + ColoreTemperatura() + ">" + temperatura + " °C</color></size>\n"
                   + stato + "\n"
                   + "<size=60%>MQTT: " + (datiVecchi ? "<color=#f87171>nessun dato da 10 s</color>" : statoMqtt)
                   + "   Latenza: " + ultimaLatenza + "\n"
                   + (esitoComando != "" ? esitoComando + "\n" : "")
                   + "Grilletto sul pannello: accendi / spegni   Grilletto sulla X: rimuovi</size>";
    }

    // Colore della temperatura per fascia, come nel pannello WebXR:
    // azzurra sotto 25 °C, verde fino a 32 °C, arancione oltre; grigia se i dati sono vecchi.
    string ColoreTemperatura()
    {
        if (datiVecchi) return "#64748b";
        if (!float.TryParse(temperatura, System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out float t)) return "#e2e8f0";
        if (t < 25) return "#38bdf8";
        if (t < 32) return "#4ade80";
        return "#fb923c";
    }

    // Invia il comando opposto allo stato attuale.
    // Il pannello cambia solo quando la macchina conferma il nuovo stato.
    public async void InviaComando()
    {
        // Prima non succedeva niente se MQTT non era connesso: ora lo scriviamo sul pannello
        if (client == null || !client.IsConnected)
        {
            esitoComando = "<color=#f87171>Comando non inviato: MQTT non connesso</color>";
            daAggiornare = true;
            Debug.Log("PannelloMqtt: comando non inviato, MQTT non connesso (" + idMacchina + ")");
            return;
        }
        string comando = statoMacchina == "ON" ? "OFF" : "ON";
        esitoComando = "Comando " + comando + " inviato a " + idMacchina + ", attendo conferma...";
        daAggiornare = true;
        comandoAtteso = comando;
        cronometro.Restart();
        var messaggio = new MqttApplicationMessageBuilder()
            .WithTopic(TOPIC_CMD)
            .WithPayload(comando)
            .Build();
        await client.PublishAsync(messaggio);
        Debug.Log("PannelloMqtt: comando " + comando + " inviato su " + TOPIC_CMD);
    }

    async void OnDestroy()
    {
        if (client != null && client.IsConnected) await client.DisconnectAsync();
    }
}
