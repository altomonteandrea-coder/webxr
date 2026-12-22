// Pubblica su MQTT quello che YOLO vede (Modifica tesi: YOLO su MQTT, 22 dicembre).
//
// Una volta al secondo invia l'ultimo risultato di YOLO sul topic
//   unirc-diies-xr/rilevamenti/<postazione>      (es. unirc-diies-xr/rilevamenti/scrivania1)
// con un messaggio JSON come questo:
//   {"postazione":"scrivania1","modalita":"visore","ora":"2026-12-22T10:15:03Z","numero":2,
//    "oggetti":[{"classe":"person","confidenza":0.87},{"classe":"keyboard","confidenza":0.61}]}
// Lo script ponte (ponte_mongodb.py) lo salva in MongoDB nella collection "rilevamenti".
// La postazione è la stessa del QR dell'altra app (scrivania1, scrivania2): così le due app
// sono collegate a livello di dati, nello stesso broker e nello stesso database.
//
// Come si usa: aggiungere questo componente a un oggetto della Scena_YOLO (es. SentisInferenceManagerPrefab),
// trascinare in "Etichette" lo stesso file delle classi del modello (SentisYoloClasses) e impostare il broker.
// Richiede MQTTnet 4.3.7 (MQTTnet.dll in Assets/Plugins), come l'app QR.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using MQTTnet;
using MQTTnet.Client;
using UnityEngine;

public class PubblicaRilevamenti : MonoBehaviour
{
    // --- Configurazione ---
    public string broker = "192.168.87.172";   // IP del PC del laboratorio con Mosquitto
    public int porta = 1884;                    // porta di mosquitto/lab.conf
    public string idPostazione = "scrivania1";  // stessa postazione del QR
    public TextAsset etichette;                 // file con i nomi delle classi, uno per riga (SentisYoloClasses)
    public float intervallo = 1f;               // secondi tra un messaggio e l'altro

    // Ultimo risultato di YOLO, scritto da Registra() e letto da Update()
    static PubblicaRilevamenti istanza;
    readonly List<int> ultimeClassi = new List<int>();
    readonly List<float> ultimeConfidenze = new List<float>();
    bool ultimoDaEdge = false;
    bool nuovoRisultato = false;

    string[] nomi;
    IMqttClient client;
    bool connessioneInCorso = false;
    bool inChiusura = false;
    float prossimoTentativo = 0f;
    float prossimoInvio = 0f;
    int inviati = 0;

    void Awake()
    {
        istanza = this;
        nomi = etichette != null ? etichette.text.Split('\n') : new string[0];
        client = new MqttFactory().CreateMqttClient();
    }

    // Chiamata da SentisInferenceRunManager dopo ogni inferenza.
    // confidenze può essere null: in quel caso il messaggio non contiene la confidenza.
    public static void Registra(List<(int classId, Vector4 boundingBox)> rilevamenti, List<float> confidenze, bool edge)
    {
        if (istanza == null) return;
        istanza.ultimeClassi.Clear();
        istanza.ultimeConfidenze.Clear();
        for (int i = 0; i < rilevamenti.Count; i++)
        {
            istanza.ultimeClassi.Add(rilevamenti[i].classId);
            istanza.ultimeConfidenze.Add(confidenze != null && i < confidenze.Count ? confidenze[i] : -1f);
        }
        istanza.ultimoDaEdge = edge;
        istanza.nuovoRisultato = true;
    }

    void Update()
    {
        // Riconnessione automatica, come nel pannello dell'app QR
        if (!client.IsConnected && !connessioneInCorso && !inChiusura && Time.time >= prossimoTentativo)
            Connetti();

        // Un messaggio al secondo, solo se c'è un risultato nuovo di YOLO
        if (Time.time < prossimoInvio || !nuovoRisultato || !client.IsConnected) return;
        prossimoInvio = Time.time + intervallo;
        nuovoRisultato = false;
        Invia(ComponiMessaggio());
    }

    // Costruisce il JSON a mano: niente librerie in più
    string ComponiMessaggio()
    {
        var c = CultureInfo.InvariantCulture;
        var s = new StringBuilder();
        s.Append("{\"postazione\":\"").Append(idPostazione).Append("\"");
        s.Append(",\"modalita\":\"").Append(ultimoDaEdge ? "edge" : "visore").Append("\"");
        s.Append(",\"ora\":\"").Append(System.DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", c)).Append("\"");
        s.Append(",\"numero\":").Append(ultimeClassi.Count);
        s.Append(",\"oggetti\":[");
        for (int i = 0; i < ultimeClassi.Count; i++)
        {
            if (i > 0) s.Append(",");
            int id = ultimeClassi[i];
            string classe = id >= 0 && id < nomi.Length ? nomi[id].Trim() : id.ToString();
            s.Append("{\"classe\":\"").Append(classe).Append("\"");
            if (ultimeConfidenze[i] >= 0)
                s.Append(",\"confidenza\":").Append(ultimeConfidenze[i].ToString("0.00", c));
            s.Append("}");
        }
        s.Append("]}");
        return s.ToString();
    }

    async void Invia(string json)
    {
        try
        {
            var messaggio = new MqttApplicationMessageBuilder()
                .WithTopic("unirc-diies-xr/rilevamenti/" + idPostazione)
                .WithPayload(json)
                .Build();
            await client.PublishAsync(messaggio);
            inviati++;
            if (inviati % 10 == 1) Debug.Log("[Rilevamenti] inviati " + inviati + ", ultimo: " + json);
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[Rilevamenti] invio fallito: " + ex.Message);
        }
    }

    async void Connetti()
    {
        connessioneInCorso = true;
        try
        {
            var opzioni = new MqttClientOptionsBuilder()
                .WithTcpServer(broker, porta)
                .WithTimeout(System.TimeSpan.FromSeconds(5))
                .Build();
            await client.ConnectAsync(opzioni);
            Debug.Log("[Rilevamenti] connesso a " + broker + ":" + porta + " (postazione " + idPostazione + ")");
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("[Rilevamenti] connessione a " + broker + ":" + porta + " fallita (" + ex.Message + ")");
        }
        prossimoTentativo = Time.time + 5f;
        connessioneInCorso = false;
    }

    async void OnDestroy()
    {
        inChiusura = true;
        if (istanza == this) istanza = null;
        if (client != null && client.IsConnected) await client.DisconnectAsync();
    }
}
