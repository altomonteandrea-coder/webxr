// Esperimenti 3 e 4 in Unity: pannello "Macchina 1" che mostra temperatura e stato via MQTT,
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
    const string TOPIC_TEMP  = "unirc-diies-xr/macchina1/temperatura";
    const string TOPIC_STATO = "unirc-diies-xr/macchina1/stato";
    const string TOPIC_CMD   = "unirc-diies-xr/macchina1/comando";

    // Il testo 3D da aggiornare (trascinalo qui dall'Inspector)
    public TextMeshPro testo;

    IMqttClient client;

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

    async void Start()
    {
        client = new MqttFactory().CreateMqttClient();

        client.ApplicationMessageReceivedAsync += e =>
        {
            string topic = e.ApplicationMessage.Topic;
            string valore = e.ApplicationMessage.ConvertPayloadToString();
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
        // Grilletto del controller destro (tasto T nel Meta XR Simulator): accende / spegne
        if (OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, OVRInput.Controller.RTouch))
            InviaComando();

        if (!daAggiornare || testo == null) return;
        daAggiornare = false;

        string stato = statoMacchina == "ON" ? "<color=#16a34a>ACCESA</color>"
                     : statoMacchina == "OFF" ? "<color=#dc2626>SPENTA</color>"
                     : "<color=#64748b>STATO SCONOSCIUTO</color>";

        testo.text = "<b>Macchina 1</b>\n"
                   + "<size=150%>" + temperatura + " °C</size>\n"
                   + stato + "\n"
                   + "<size=60%>MQTT: " + statoMqtt + "   Latenza: " + ultimaLatenza + "\n"
                   + "Grilletto: accendi / spegni</size>";
    }

    // Invia il comando opposto allo stato attuale.
    // Il pannello cambia solo quando la macchina conferma il nuovo stato.
    async void InviaComando()
    {
        if (client == null || !client.IsConnected) return;
        string comando = statoMacchina == "ON" ? "OFF" : "ON";
        comandoAtteso = comando;
        cronometro.Restart();
        var messaggio = new MqttApplicationMessageBuilder()
            .WithTopic(TOPIC_CMD)
            .WithPayload(comando)
            .Build();
        await client.PublishAsync(messaggio);
        Debug.Log("Comando inviato: " + comando);
    }

    async void OnDestroy()
    {
        if (client != null && client.IsConnected) await client.DisconnectAsync();
    }
}
