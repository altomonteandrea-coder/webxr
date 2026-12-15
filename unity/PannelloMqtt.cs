// Pannello di una macchina (di default "Macchina 1") che mostra temperatura e stato via MQTT,
// e invia il comando ON/OFF (digital twin).
// Stessi topic del WebXR, quindi funziona con macchine.html / macchina.html aperte nel browser.
// Richiede MQTTnet 4.3.7 (MQTTnet.dll in Assets/Plugins) e TextMeshPro.
//
// Versione 2 (15 dicembre): riconnessione automatica, broker impostato da QrAncoraggio,
//   latenza scritta nel log ("[Latenza] macchina;broker;ms").
// Versione 3 (15 dicembre):
//   - nuovo aspetto: titolo, temperatura grande, stato in un riquadro colorato, dettagli in righe piccole;
//   - più dettagli: min/max e andamento della temperatura, da quanto è accesa, età dell'ultimo dato,
//     latenza ultima/media/min/max, chi ha cambiato lo stato (visore o interruttore locale);
//   - timeout del comando (3 s) e niente comandi doppi mentre si aspetta la conferma;
//   - soglia di allarme sulla temperatura (sfondo rosso + scritta);
//   - vibrazione del controller quando la macchina conferma il comando;
//   - lo sfondo si adatta al testo e la X si sposta nel suo angolo in alto a destra.

using System.Collections.Generic;
using System.Threading.Tasks;
using MQTTnet;
using MQTTnet.Client;
using TMPro;
using UnityEngine;

public class PannelloMqtt : MonoBehaviour
{
    // --- Configurazione ---
    // Broker pubblico di test, oppure l'indirizzo IP del broker del laboratorio (es. "192.168.1.25").
    // Se il pannello nasce da un QR, QrAncoraggio sovrascrive questi due valori con i suoi.
    public string broker = "test.mosquitto.org";
    public int porta = 1883;

    // Quale macchina mostra questo pannello: QrAncoraggio lo imposta in base al QR
    public string idMacchina = "macchina1";

    // true: il pannello ascolta da solo il grilletto. QrAncoraggio lo mette a false.
    public bool grillettoDiretto = true;

    // Il testo 3D da aggiornare (trascinalo qui dall'Inspector)
    public TextMeshPro testo;

    // Nome mostrato in cima al pannello (QrAncoraggio lo sostituisce con il nome letto dal QR)
    public string nome = "Macchina 1";

    // Testo del QR da cui è nato il pannello (es. "scrivania1"), solo da mostrare
    public string qrOrigine = "";

    // Sopra questa temperatura il pannello va in allarme (sfondo rosso)
    public float sogliaAllarme = 32f;

    // Secondi di attesa della conferma prima di dire "nessuna conferma"
    public float timeoutComando = 3f;

    // Ogni quanti secondi riprovare la connessione se il broker non risponde
    public float attesaRiconnessione = 5f;

    // Sfondo del pannello (il rettangolo scuro dietro il testo). Se lo lasci vuoto, lo cerco da solo
    // tra i figli del pannello. Con "adattaSfondo" la sua misura segue il testo.
    public Renderer sfondo;
    public bool adattaSfondo = true;
    public float margine = 0.02f;   // spazio tra testo e bordo dello sfondo, in metri

    // La X per rimuovere il pannello: la crea QrAncoraggio, qui la teniamo nell'angolo dello sfondo
    [HideInInspector] public Transform pulsanteX;

    string TOPIC_TEMP, TOPIC_STATO, TOPIC_CMD;
    IMqttClient client;
    bool anteprima = false;

    // Connessione
    bool connessioneInCorso = false;
    bool inChiusura = false;
    float prossimoTentativo = 0f;
    int tentativiFalliti = 0;
    string statoMqtt = "connessione...";

    // Dati della macchina (scritti dal thread di MQTT, letti in Update)
    string statoMacchina = "?";
    float temperatura = float.NaN;
    float tMin = float.MaxValue, tMax = float.MinValue;
    readonly Queue<float> ultimeTemperature = new Queue<float>();   // ultimi ~12 s, per l'andamento
    System.DateTime ultimoMessaggio = System.DateTime.MinValue;
    System.DateTime accesaDa = System.DateTime.MinValue;
    string ultimoEvento = "";
    bool daAggiornare = true;
    bool vibraOra = false;

    // Comando e latenza
    readonly System.Diagnostics.Stopwatch cronometro = new System.Diagnostics.Stopwatch();
    string comandoAtteso = null;
    double ultimaLatenza = 0, sommaLatenze = 0, latMin = double.MaxValue, latMax = 0;
    int numeroLatenze = 0;

    // Colore originale dello sfondo, per tornarci quando finisce l'allarme
    Color coloreSfondo;
    bool haColore = false;   // lo shader dello sfondo ha un colore modificabile?
    bool inAllarme = false;
    float prossimoRidisegno = 0f;

    void Start()
    {
        TOPIC_TEMP  = "unirc-diies-xr/" + idMacchina + "/temperatura";
        TOPIC_STATO = "unirc-diies-xr/" + idMacchina + "/stato";
        TOPIC_CMD   = "unirc-diies-xr/" + idMacchina + "/comando";

        TrovaSfondo();

        if (GetComponent<OVRSpatialAnchor>() == null)
        {
            anteprima = true;
            if (testo != null) testo.text = "<b>" + nome + "</b>\n<size=60%>Anteprima</size>";
            return;
        }

        client = new MqttFactory().CreateMqttClient();
        client.ApplicationMessageReceivedAsync += e =>
        {
            RiceviMessaggio(e.ApplicationMessage.Topic, e.ApplicationMessage.ConvertPayloadToString());
            return Task.CompletedTask;
        };
        client.DisconnectedAsync += e =>
        {
            if (!inChiusura) statoMqtt = "disconnesso, riprovo...";
            daAggiornare = true;
            return Task.CompletedTask;
        };
    }

    // Messaggio arrivato dal broker (gira sul thread di MQTT: qui salviamo solo i valori)
    void RiceviMessaggio(string topic, string valore)
    {
        ultimoMessaggio = System.DateTime.UtcNow;

        if (topic == TOPIC_TEMP &&
            float.TryParse(valore, System.Globalization.NumberStyles.Float,
                           System.Globalization.CultureInfo.InvariantCulture, out float t))
        {
            temperatura = t;
            if (t < tMin) tMin = t;
            if (t > tMax) tMax = t;
            lock (ultimeTemperature)
            {
                ultimeTemperature.Enqueue(t);
                if (ultimeTemperature.Count > 6) ultimeTemperature.Dequeue();   // 6 valori = circa 12 s
            }
        }

        if (topic == TOPIC_STATO)
        {
            string precedente = statoMacchina;
            statoMacchina = valore;
            if (valore == "ON" && precedente != "ON") accesaDa = System.DateTime.UtcNow;

            if (valore == comandoAtteso)
            {
                // Conferma del nostro comando: misuriamo il tempo di andata e ritorno
                ultimaLatenza = cronometro.Elapsed.TotalMilliseconds;
                sommaLatenze += ultimaLatenza;
                numeroLatenze++;
                if (ultimaLatenza < latMin) latMin = ultimaLatenza;
                if (ultimaLatenza > latMax) latMax = ultimaLatenza;
                comandoAtteso = null;
                vibraOra = true;
                ultimoEvento = "Comando " + valore + " confermato dalla macchina";
                Debug.Log("[Latenza] " + idMacchina + ";" + broker + ";" + ultimaLatenza.ToString("0.0"));
            }
            else if (precedente != "?" && precedente != valore)
            {
                ultimoEvento = valore == "OFFLINE" ? "La macchina è andata offline"
                                                   : "Stato cambiato dalla macchina (interruttore locale)";
            }
        }
        daAggiornare = true;
    }

    // Un tentativo di connessione: se va bene si iscrive ai topic, se fallisce programma il prossimo
    async void Connetti()
    {
        connessioneInCorso = true;
        statoMqtt = tentativiFalliti == 0 ? "connessione..." : "riprovo (" + tentativiFalliti + ")...";
        daAggiornare = true;
        try
        {
            var opzioni = new MqttClientOptionsBuilder()
                .WithTcpServer(broker, porta)
                .WithTimeout(System.TimeSpan.FromSeconds(5))
                .Build();
            await client.ConnectAsync(opzioni);

            var iscrizioni = new MqttFactory().CreateSubscribeOptionsBuilder()
                .WithTopicFilter(f => f.WithTopic(TOPIC_TEMP))
                .WithTopicFilter(f => f.WithTopic(TOPIC_STATO))
                .Build();
            await client.SubscribeAsync(iscrizioni);

            statoMqtt = "connesso";
            tentativiFalliti = 0;
            Debug.Log("[MQTT] " + idMacchina + " connesso a " + broker + ":" + porta);
        }
        catch (System.Exception ex)
        {
            tentativiFalliti++;
            statoMqtt = "broker non raggiungibile";
            Debug.LogWarning("[MQTT] " + idMacchina + ": connessione a " + broker + " fallita (" + ex.Message + ")");
        }
        prossimoTentativo = Time.time + attesaRiconnessione;
        connessioneInCorso = false;
        daAggiornare = true;
    }

    void Update()
    {
        if (anteprima || client == null) return;

        // Riconnessione automatica
        if (!client.IsConnected && !connessioneInCorso && !inChiusura && Time.time >= prossimoTentativo)
            Connetti();

        if (grillettoDiretto && OVRInput.GetDown(OVRInput.RawButton.RIndexTrigger))
            InviaComando();

        // Timeout: la macchina non ha confermato entro il tempo previsto
        if (comandoAtteso != null && cronometro.Elapsed.TotalSeconds > timeoutComando)
        {
            ultimoEvento = "<color=#f87171>Nessuna conferma dalla macchina (" + timeoutComando + " s)</color>";
            Debug.LogWarning("[MQTT] " + idMacchina + ": nessuna conferma per il comando " + comandoAtteso);
            comandoAtteso = null;
            daAggiornare = true;
        }

        // Vibrazione breve quando arriva la conferma (va fatta sul thread principale)
        if (vibraOra)
        {
            vibraOra = false;
            OVRInput.SetControllerVibration(1f, 0.6f, OVRInput.Controller.RTouch);
            Invoke(nameof(FermaVibrazione), 0.15f);
        }

        // Ridisegno ogni secondo, per aggiornare "ultimo dato X s fa" e "accesa da"
        if (Time.time >= prossimoRidisegno) { prossimoRidisegno = Time.time + 1f; daAggiornare = true; }

        if (!daAggiornare || testo == null) return;
        daAggiornare = false;
        testo.text = ComponiTesto();
        AggiornaSfondoEX();
    }

    void FermaVibrazione()
    {
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
    }

    // Tutto il contenuto del pannello, riga per riga
    string ComponiTesto()
    {
        double secondiDato = ultimoMessaggio == System.DateTime.MinValue ? -1
                           : (System.DateTime.UtcNow - ultimoMessaggio).TotalSeconds;
        bool datiVecchi = secondiDato > 10;
        bool haTemperatura = !float.IsNaN(temperatura);
        inAllarme = haTemperatura && !datiVecchi && temperatura >= sogliaAllarme;

        string grigio = "#94a3b8";
        string s = "";

        // Titolo e identificativo
        s += "<align=center><size=120%><b>" + nome + "</b></size>\n";
        s += "<size=55%><color=" + grigio + ">" + idMacchina + (qrOrigine != "" ? "  ·  QR " + qrOrigine : "") + "</color></size>\n";

        // Temperatura grande, con minima, massima e andamento
        string valoreT = haTemperatura ? F(temperatura) : "--";
        s += "<size=190%><b><color=" + ColoreTemperatura(datiVecchi) + ">" + valoreT + "</color></b></size><size=90%> °C</size>\n";
        if (haTemperatura)
            s += "<size=55%><color=" + grigio + ">min " + F(tMin) + "  ·  max " + F(tMax) + "  ·  " + Andamento() + "</color></size>\n";

        // Allarme
        if (inAllarme)
            s += "<size=80%><color=#fca5a5><b>ATTENZIONE: temperatura sopra " + F(sogliaAllarme) + " °C</b></color></size>\n";

        // Stato in un riquadro colorato
        string badge = statoMacchina == "ON" ? "<mark=#16a34a99><b>  ACCESA  </b></mark>"
                     : statoMacchina == "OFF" ? "<mark=#dc262699><b>  SPENTA  </b></mark>"
                     : statoMacchina == "OFFLINE" ? "<mark=#47556999><b>  OFFLINE  </b></mark>"
                     : "<mark=#47556999><b>  STATO SCONOSCIUTO  </b></mark>";
        s += badge;
        if (statoMacchina == "ON" && accesaDa != System.DateTime.MinValue)
            s += "<size=60%>  da " + Durata((System.DateTime.UtcNow - accesaDa).TotalSeconds) + "</size>";
        s += "\n</align>";

        // Dettagli tecnici, allineati a sinistra
        s += "<align=left><size=52%>";
        string coloreMqtt = statoMqtt == "connesso" ? "#4ade80" : "#fbbf24";
        s += "<color=" + grigio + ">RETE</color>   MQTT <color=" + coloreMqtt + ">" + statoMqtt + "</color> (" + broker + ")";
        if (secondiDato >= 0)
            s += "  ·  ultimo dato " + (datiVecchi ? "<color=#f87171>" : "") + secondiDato.ToString("0") + " s fa" + (datiVecchi ? "</color>" : "");
        s += "\n";

        s += "<color=" + grigio + ">LATENZA</color>   ";
        s += numeroLatenze == 0 ? "--"
           : "ultima " + ultimaLatenza.ToString("0") + " ms  ·  media " + (sommaLatenze / numeroLatenze).ToString("0")
             + "  ·  min " + latMin.ToString("0") + "  ·  max " + latMax.ToString("0") + "  (" + numeroLatenze + " misure)";
        s += "\n";

        string evento = comandoAtteso != null ? "Comando " + comandoAtteso + " inviato, attendo conferma..." : ultimoEvento;
        s += "<color=" + grigio + ">EVENTO</color>   " + (evento != "" ? evento : "--") + "\n";
        s += "</size></align>";

        // Comandi
        s += "<align=center><size=48%><color=#64748b>Grilletto sul pannello: accendi / spegni   ·   A sulla X: rimuovi</color></size></align>";
        return s;
    }

    // Colore della temperatura: azzurra sotto 25 °C, verde fino alla soglia, rossa oltre; grigia se i dati sono vecchi
    string ColoreTemperatura(bool datiVecchi)
    {
        if (datiVecchi || float.IsNaN(temperatura)) return "#64748b";
        if (temperatura < 25) return "#38bdf8";
        if (temperatura < sogliaAllarme) return "#4ade80";
        return "#f87171";
    }

    // Confronta il valore più recente con quello di circa 10 s prima
    string Andamento()
    {
        float[] valori;
        lock (ultimeTemperature) valori = ultimeTemperature.ToArray();
        if (valori.Length < 3) return "andamento --";
        float differenza = valori[valori.Length - 1] - valori[0];
        if (differenza > 1f) return "in salita";
        if (differenza < -1f) return "in calo";
        return "stabile";
    }

    string F(float v) => v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    // 75 -> "1 min 15 s"
    string Durata(double secondi)
    {
        int s = (int)secondi;
        return s < 60 ? s + " s" : (s / 60) + " min " + (s % 60) + " s";
    }

    // Se nell'Inspector non è indicato lo sfondo, prendiamo il primo rettangolo figlio che non è un testo
    void TrovaSfondo()
    {
        if (sfondo == null)
            foreach (MeshRenderer r in GetComponentsInChildren<MeshRenderer>())
                if (r.GetComponent<TMP_Text>() == null) { sfondo = r; break; }
        if (sfondo == null) { Debug.LogWarning("[Pannello] sfondo non trovato: il testo resta senza riquadro adattato"); return; }

        // Se il testo è figlio dello sfondo, ridimensionando lo sfondo si ingrandirebbe anche il testo: non lo facciamo
        if (testo != null && testo.transform.IsChildOf(sfondo.transform))
        {
            adattaSfondo = false;
            Debug.LogWarning("[Pannello] il testo è figlio dello sfondo: lo sfondo non viene adattato");
        }
        haColore = sfondo.material.HasProperty("_Color");
        if (haColore) coloreSfondo = sfondo.material.color;
    }

    // Lo sfondo prende la misura del testo (più un margine) e la X va nel suo angolo in alto a destra
    void AggiornaSfondoEX()
    {
        testo.ForceMeshUpdate();
        Bounds b = testo.textBounds;   // ingombro del testo, nelle coordinate del testo
        if (b.size.x < 0.0001f) return;

        Transform t = testo.transform;
        Vector3 centro = t.TransformPoint(b.center);
        float larghezza = b.size.x * t.lossyScale.x + 2 * margine;
        float altezza   = b.size.y * t.lossyScale.y + 2 * margine;

        if (sfondo != null)
        {
            if (adattaSfondo)
            {
                Transform f = sfondo.transform;
                f.rotation = t.rotation;
                f.position = centro + t.forward * 0.005f;   // mezzo centimetro dietro il testo
                Vector3 scalaPadre = f.parent != null ? f.parent.lossyScale : Vector3.one;
                f.localScale = new Vector3(larghezza / scalaPadre.x, altezza / scalaPadre.y, f.localScale.z);
            }
            // Allarme: sfondo rosso scuro; altrimenti il suo colore originale
            if (haColore) sfondo.material.color = inAllarme ? new Color(0.45f, 0.05f, 0.05f, coloreSfondo.a) : coloreSfondo;
        }

        // La X nell'angolo in alto a destra, un centimetro davanti allo sfondo
        if (pulsanteX != null)
        {
            pulsanteX.rotation = t.rotation;
            pulsanteX.position = centro + t.right * (larghezza / 2 - 0.03f) + t.up * (altezza / 2 - 0.03f) - t.forward * 0.01f;
        }
    }

    // Invia il comando opposto allo stato attuale. Il pannello cambia solo quando la macchina conferma.
    public async void InviaComando()
    {
        if (client == null || !client.IsConnected)
        {
            ultimoEvento = "<color=#f87171>Comando non inviato: MQTT non connesso</color>";
            daAggiornare = true;
            return;
        }
        // Un comando alla volta: finché aspettiamo la conferma, i grilletti in più vengono ignorati
        if (comandoAtteso != null) return;

        string comando = statoMacchina == "ON" ? "OFF" : "ON";
        comandoAtteso = comando;
        cronometro.Restart();
        daAggiornare = true;
        var messaggio = new MqttApplicationMessageBuilder()
            .WithTopic(TOPIC_CMD)
            .WithPayload(comando)
            .Build();
        await client.PublishAsync(messaggio);
        Debug.Log("[MQTT] comando " + comando + " inviato su " + TOPIC_CMD);
    }

    async void OnDestroy()
    {
        inChiusura = true;
        if (client != null && client.IsConnected) await client.DisconnectAsync();
    }
}
