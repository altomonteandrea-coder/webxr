// Ancoraggio con QR code, con conferma dell'utente.
// Quando il visore riconosce un QR (es. "scrivania1"), sopra il codice compare una domanda:
//   "Scrivania 1 - Ancorare qui il pannello?  Grilletto = Sì   B = No"
// Con il grilletto il pannello viene creato sopra il QR e fissato con una spatial anchor; con B la domanda sparisce.
// Per togliere un pannello: punta il controller destro sulla X in alto a destra del pannello e premi il grilletto.
//
// Richiede MRUK con "QR Code Tracking Enabled", il permesso Dati spaziali,
// le funzioni sperimentali attive e TextMeshPro (già usato dal pannello). Funziona solo sul visore vero.
//
// Versione 3 (3 dicembre): domanda di conferma + cubetto di debug sul QR + attesa di IsTracked.
// Versione 4 (4 dicembre): il pannello prende il nome del QR (titolo e nome nella Hierarchy).
// Versione 5 (4 dicembre): pulsante X sul pannello per rimuoverlo (puntato col controller destro + A).
// Versione 6 (4 dicembre): ogni QR mostra la sua macchina (scrivania1 -> macchina1, scrivania2 -> macchina2).
// Versione 7 (4 dicembre): il grilletto comanda solo il pannello puntato col raggio.
// Versione 8 (9 dicembre): pannelli persistenti. L'app ricorda i QR confermati (PlayerPrefs):
//   dopo un riavvio, quando rivede quel QR, ricrea il pannello da sola senza domanda.
//   Con la X il QR viene dimenticato e la volta dopo si torna a chiedere.
// Versione 9 (9 dicembre): convive con YOLO. Il sample di YOLO usa A e B, quindi il QR usa solo il grilletto:
//   domanda: grilletto = Sì, B = No (B nel sample cancella solo i segnalini, è innocuo);
//   X sul pannello: si punta col raggio e si preme il grilletto.
//   La domanda ora ha uno sfondo scuro e un titolo, per leggerla meglio.
// Versione 10 (9-11 dicembre): scritta di aiuto davanti all'utente ("Guarda il QR della postazione...")
//   che dice anche cosa sta succedendo: QR visto, MRUK mancante, ecc. Serve a chi usa il visore
//   e a noi per capire i problemi senza leggere il log.
// Versione 11 (15 dicembre): broker MQTT impostato qui, in un solo punto (campi "Broker Mqtt" e
//   "Porta Mqtt"), e passato a ogni pannello creato. Per usare il broker del laboratorio basta
//   scrivere qui il suo indirizzo IP, senza toccare il prefab del pannello.
// Versione 12 (15 dicembre): ora che QR e YOLO sono due app separate, la X si preme di nuovo con A
//   (punta la X col raggio e premi A). Il grilletto resta per accendere/spegnere la macchina del
//   pannello puntato; se si punta una X il grilletto non fa niente, per non comandare per sbaglio.
// Versione 13 (15 dicembre): passa al pannello anche il testo del QR e la sua X, così il pannello
//   (PannelloMqtt v3) può mostrare il QR e tenere la X nell'angolo dello sfondo, che ora si adatta al testo.

using System.Collections.Generic;
using Meta.XR.MRUtilityKit;
using TMPro;
using UnityEngine;

public class QrAncoraggio : MonoBehaviour
{
    // --- Da collegare nell'Inspector ---
    public GameObject prefabPannello;    // il prefab "Pannello"
    public Transform testa;              // Camera Rig > TrackingSpace > CenterEyeAnchor
    public float altezzaSopraQr = 0.15f; // il pannello compare 15 cm sopra il QR
    public Material materialeCubetto;    // facoltativo: es. MaterialeMirino (senza, il cubetto è magenta)
    public Material materialeSfondo;     // facoltativo: es. SfondoPannello, sfondo scuro dietro la domanda
    public Transform controllerDestro;   // Camera Rig > TrackingSpace > RightHandAnchor > RightControllerAnchor
    public float pausaDomanda = 10f;     // dopo un "No" o una rimozione, secondi prima di richiedere

    // Broker MQTT usato da tutti i pannelli: "test.mosquitto.org" (pubblico, solo dati finti)
    // oppure l'indirizzo IP del PC del laboratorio su cui gira Mosquitto (es. "192.168.1.25")
    public string brokerMqtt = "test.mosquitto.org";
    public int portaMqtt = 1883;

    // Posizione della X rispetto al centro del pannello, in metri (destra, alto).
    // Se la X non cade nell'angolo del tuo pannello, regola questi due valori dall'Inspector.
    public float xVersoDestra = 0.22f;
    public float xVersoAlto = 0.14f;

    // Letto da PosaSuSuperficie: mentre c'è una domanda aperta (o appena chiusa), il tasto A
    // serve a rispondere e non deve posare un pannello sulla superficie.
    // Ora vale anche quando il raggio punta una X: in quel caso A serve a rimuovere il pannello.
    public static bool Occupato => domandaAperta || Time.frameCount == frameUltimaRisposta || puntaUnaX;
    static bool domandaAperta = false;
    static bool puntaUnaX = false;
    static int frameUltimaRisposta = -1;

    // Contenuto del QR -> pannello già creato (evita doppioni se lo stesso QR viene rivisto)
    readonly Dictionary<string, GameObject> pannelliCreati = new Dictionary<string, GameObject>();

    // Contenuto del QR -> il QR tracciato da MRUK (serve per richiedere dopo una rimozione)
    readonly Dictionary<string, MRUKTrackable> qrPerContenuto = new Dictionary<string, MRUKTrackable>();

    // Contenuto del QR -> istante (Time.time) prima del quale non rifacciamo la domanda
    readonly Dictionary<string, float> pausaFinoA = new Dictionary<string, float>();

    // Pulsante X di ogni pannello: il suo collider -> il contenuto del QR del pannello
    readonly Dictionary<Collider, string> pulsantiX = new Dictionary<Collider, string>();
    TextMeshPro xEvidenziata;   // la X attualmente puntata (diventa rossa e più grande)
    LineRenderer raggio;        // raggio sottile dal controller, visibile quando ci sono pannelli

    // QR segnalati da MRUK ma non ancora "agganciati": li controlliamo a ogni frame
    readonly List<MRUKTrackable> inAttesa = new List<MRUKTrackable>();

    // La domanda attualmente mostrata (una sola alla volta)
    MRUKTrackable qrDellaDomanda;
    string contenutoDellaDomanda;
    TextMeshPro testoDomanda;

    // QR confermati con "Grilletto = Sì": restano salvati nel visore anche dopo la chiusura dell'app
    const string chiaveSalvataggio = "QrConfermati";
    readonly HashSet<string> qrConfermati = new HashSet<string>();

    // Scritta di aiuto che segue lo sguardo dell'utente
    TextMeshPro suggerimento;
    string testoSuggerimento = "Guarda il QR della postazione\nper aprire il suo pannello";

    void Start()
    {
        CaricaQrConfermati();

        // Raggio dal controller, per vedere dove si punta quando si vuole premere una X
        raggio = new GameObject("RaggioController").AddComponent<LineRenderer>();
        raggio.positionCount = 2;
        raggio.startWidth = 0.004f;
        raggio.endWidth = 0.001f;
        if (materialeCubetto != null) raggio.material = materialeCubetto;
        raggio.enabled = false;

        CreaSuggerimento();

        // Senza MRUK nella scena i QR non possono essere riconosciuti: lo diciamo a voce alta
        if (MRUK.Instance == null)
        {
            testoSuggerimento = "<color=#FF6060>Errore: MRUK non trovato nella scena</color>";
            Debug.LogError("[QR] MRUK non trovato nella scena");
            return;
        }

        // Ci "iscriviamo" all'evento di MRUK che scatta quando compare un nuovo oggetto tracciato
        MRUK.Instance.SceneSettings.TrackableAdded.AddListener(QuandoTrovaTrackable);
        Debug.Log("[QR] QrAncoraggio avviato: in ascolto dei QR (broker MQTT: " + brokerMqtt + ":" + portaMqtt + ")");
    }

    // Crea la scritta di aiuto (testo + sfondo scuro), come la domanda ma più piccola
    void CreaSuggerimento()
    {
        GameObject oggetto = new GameObject("SuggerimentoQr");
        suggerimento = oggetto.AddComponent<TextMeshPro>();
        suggerimento.fontSize = 0.22f;
        suggerimento.alignment = TextAlignmentOptions.Center;
        suggerimento.rectTransform.sizeDelta = new Vector2(0.5f, 0.18f);

        if (materialeSfondo != null)
        {
            GameObject sfondo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(sfondo.GetComponent<Collider>());
            sfondo.GetComponent<Renderer>().material = materialeSfondo;
            sfondo.transform.SetParent(oggetto.transform, false);
            sfondo.transform.localPosition = new Vector3(0f, 0f, 0.005f);
            sfondo.transform.localScale = new Vector3(0.54f, 0.2f, 1f);
        }
    }

    // La scritta sta un metro davanti, un po' in basso, e si vede solo quando non c'è altro da fare
    void AggiornaSuggerimento()
    {
        if (suggerimento == null || testa == null) return;

        bool mostra = !domandaAperta && pannelliCreati.Count == 0;
        suggerimento.gameObject.SetActive(mostra);
        if (!mostra) return;

        suggerimento.text = testoSuggerimento;
        Vector3 avanti = testa.forward; avanti.y = 0;
        if (avanti.sqrMagnitude < 0.0001f) avanti = Vector3.forward;
        Vector3 posizione = testa.position + avanti.normalized * 1.0f + Vector3.down * 0.3f;
        suggerimento.transform.position = Vector3.Lerp(suggerimento.transform.position, posizione, 0.1f);
        suggerimento.transform.rotation = RotazioneVersoUtente(suggerimento.transform.position);
    }

    void QuandoTrovaTrackable(MRUKTrackable trackable)
    {
        Debug.Log("[QR] Trackable segnalato da MRUK, tipo: " + trackable.TrackableType);

        // MRUK traccia anche altri oggetti (es. tastiere): teniamo solo i QR code
        if (trackable.TrackableType != OVRAnchor.TrackableType.QRCode) return;
        testoSuggerimento = "QR visto, un attimo...";

        // Cubetto di debug "figlio" del QR: segue il QR e mostra dove il visore pensa che sia
        GameObject cubetto = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(cubetto.GetComponent<Collider>());
        if (materialeCubetto != null) cubetto.GetComponent<Renderer>().material = materialeCubetto;
        cubetto.transform.SetParent(trackable.transform, false);
        cubetto.transform.localScale = Vector3.one * 0.03f; // 3 cm

        // La domanda la mostriamo in Update(), quando la posizione del QR è valida
        inAttesa.Add(trackable);
    }

    void Update()
    {
        AggiornaSuggerimento();

        if (raggio == null) return; // Start non è arrivato in fondo

        if (domandaAperta)
        {
            raggio.enabled = false; // durante la domanda il grilletto serve a rispondere
            GestisciDomanda();
        }
        else
        {
            CercaQrDaChiedere();
            ControllaPulsantiX();
        }
    }

    // Cerca un QR già agganciato per cui ha senso fare la domanda
    void CercaQrDaChiedere()
    {
        // Scorriamo la lista al contrario così possiamo togliere elementi senza problemi
        for (int i = inAttesa.Count - 1; i >= 0; i--)
        {
            MRUKTrackable qr = inAttesa[i];

            // Il QR è stato rimosso da MRUK: lo togliamo dalla lista
            if (qr == null) { inAttesa.RemoveAt(i); continue; }

            // Non ancora tracciato: la posizione potrebbe non essere quella vera, riproviamo dopo
            if (!qr.IsTracked) continue;

            string contenuto = qr.MarkerPayloadString;
            if (string.IsNullOrEmpty(contenuto)) contenuto = "qr-senza-testo";
            qrPerContenuto[contenuto] = qr;

            // Pannello già creato per questo QR: niente domanda
            if (pannelliCreati.ContainsKey(contenuto)) { inAttesa.RemoveAt(i); continue; }

            // QR già confermato in passato: ricreiamo il pannello subito, senza domanda
            if (qrConfermati.Contains(contenuto))
            {
                inAttesa.RemoveAt(i);
                Debug.Log("[QR] QR già confermato, ricreo il pannello: " + contenuto);
                CreaPannello(qr, contenuto);
                continue;
            }

            // In pausa (dopo un "No" o una rimozione): lo lasciamo in lista e riproviamo più tardi
            if (pausaFinoA.TryGetValue(contenuto, out float fine) && Time.time < fine) continue;

            inAttesa.RemoveAt(i);
            Debug.Log("[QR] QR trovato: " + contenuto + " in posizione " + qr.transform.position);
            ApriDomanda(qr, contenuto);
            return; // una domanda alla volta
        }
    }

    void ApriDomanda(MRUKTrackable qr, string contenuto)
    {
        qrDellaDomanda = qr;
        contenutoDellaDomanda = contenuto;
        domandaAperta = true;

        // Testo 3D creato dal codice (non serve un prefab): stesso tipo di testo del pannello
        GameObject oggetto = new GameObject("DomandaQr");
        testoDomanda = oggetto.AddComponent<TextMeshPro>();
        testoDomanda.text = "<size=120%><b>" + NomeLeggibile(contenuto) + "</b></size>\n"
                          + "Ancorare qui il pannello?\n"
                          + "<color=#7CFC00>Grilletto = Sì</color>      <color=#FF6060>B = No</color>";
        testoDomanda.fontSize = 0.3f;                        // dimensione adatta alla scala del mondo (metri)
        testoDomanda.alignment = TextAlignmentOptions.Center;
        testoDomanda.rectTransform.sizeDelta = new Vector2(0.6f, 0.22f); // riquadro di 60 x 22 cm

        // Sfondo scuro dietro il testo: un rettangolo (Quad) figlio del testo, così si muove con lui
        if (materialeSfondo != null)
        {
            GameObject sfondo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(sfondo.GetComponent<Collider>());              // non deve bloccare il raggio
            sfondo.GetComponent<Renderer>().material = materialeSfondo;
            sfondo.transform.SetParent(oggetto.transform, false);
            sfondo.transform.localPosition = new Vector3(0f, 0f, 0.005f); // mezzo centimetro dietro il testo
            sfondo.transform.localScale = new Vector3(0.66f, 0.26f, 1f);  // poco più grande del testo
        }

        Debug.Log("[QR] Domanda aperta per " + contenuto);
    }

    void GestisciDomanda()
    {
        // Il QR è sparito dal sistema mentre la domanda era aperta: la chiudiamo
        if (qrDellaDomanda == null) { ChiudiDomanda(); return; }

        // La domanda resta sopra il QR e girata verso l'utente
        Vector3 posizione = qrDellaDomanda.transform.position + Vector3.up * altezzaSopraQr;
        testoDomanda.transform.position = posizione;
        testoDomanda.transform.rotation = RotazioneVersoUtente(posizione);

        // Grilletto = Sì: creiamo il pannello sopra il QR (A è usato da YOLO)
        if (OVRInput.GetDown(OVRInput.RawButton.RIndexTrigger))
        {
            CreaPannello(qrDellaDomanda, contenutoDellaDomanda);
            qrConfermati.Add(contenutoDellaDomanda);   // da ora in poi niente domanda per questo QR
            SalvaQrConfermati();
            ChiudiDomanda();
        }
        // B = No: la domanda sparisce e ricompare solo dopo una pausa, se il QR è ancora lì
        else if (OVRInput.GetDown(OVRInput.RawButton.B))
        {
            Debug.Log("[QR] Ancoraggio rifiutato per " + contenutoDellaDomanda);
            MettiInPausa(contenutoDellaDomanda, qrDellaDomanda);
            ChiudiDomanda();
        }
    }

    void ChiudiDomanda()
    {
        if (testoDomanda != null) Destroy(testoDomanda.gameObject);
        qrDellaDomanda = null;
        domandaAperta = false;
        frameUltimaRisposta = Time.frameCount; // in questo frame il tasto è "già usato"
    }

    void CreaPannello(MRUKTrackable qr, string contenuto)
    {
        // Posizione: sopra il centro del QR; rotazione: dritto e girato verso l'utente
        Vector3 posizione = qr.transform.position + Vector3.up * altezzaSopraQr;
        GameObject pannello = Instantiate(prefabPannello, posizione, RotazioneVersoUtente(posizione));

        // Il pannello prende il nome del QR: nella Hierarchy (es. "Pannello_scrivania1")
        // e nel titolo mostrato in cima al pannello (es. "Scrivania 1")
        pannello.name = "Pannello_" + contenuto;
        PannelloMqtt dati = pannello.GetComponentInChildren<PannelloMqtt>();
        if (dati != null)
        {
            dati.nome = NomeLeggibile(contenuto);
            dati.idMacchina = MacchinaDelQr(contenuto); // il pannello mostra i dati della sua macchina
            dati.grillettoDiretto = false;              // il grilletto lo gestiamo qui: solo il pannello puntato
            dati.broker = brokerMqtt;                   // tutti i pannelli usano lo stesso broker
            dati.porta = portaMqtt;
            dati.qrOrigine = contenuto;                 // mostrato sotto il titolo
        }

        // L'ancora fissa il pannello al mondo reale in quel punto
        pannello.AddComponent<OVRSpatialAnchor>();
        pannelliCreati[contenuto] = pannello;
        Transform x = AggiungiPulsanteX(pannello, contenuto);
        if (dati != null) dati.pulsanteX = x;           // il pannello la sposta nell'angolo del suo sfondo

        Debug.Log("[QR] Pannello ancorato al QR: " + contenuto + " (dati di " + MacchinaDelQr(contenuto) + ")");
    }

    // Raggio dal controller destro: se colpisce una X la evidenzia, e con A rimuove quel pannello
    void ControllaPulsantiX()
    {
        // Raggio visibile solo se c'è almeno un pannello da poter rimuovere
        raggio.enabled = pannelliCreati.Count > 0 && controllerDestro != null;
        if (!raggio.enabled) { Evidenzia(null); puntaUnaX = false; return; }

        Ray r = new Ray(controllerDestro.position, controllerDestro.forward);
        string puntato = null;
        Vector3 fineRaggio = r.origin + r.direction * 1.5f;

        // Physics.Raycast trova il primo collider colpito; ci interessa solo se è una X
        if (Physics.Raycast(r, out RaycastHit colpo, 5f) && pulsantiX.TryGetValue(colpo.collider, out string contenuto))
        {
            puntato = contenuto;
            fineRaggio = colpo.point;
            Evidenzia(colpo.collider.GetComponent<TextMeshPro>());
        }
        else
        {
            Evidenzia(null);
        }

        puntaUnaX = puntato != null;   // letto da PosaSuSuperficie, che usa anch'esso il tasto A
        raggio.SetPosition(0, r.origin);
        raggio.SetPosition(1, fineRaggio);

        // Il grilletto che ha appena risposto alla domanda non deve fare anche un comando
        if (Time.frameCount == frameUltimaRisposta) return;

        // A sulla X: rimuove quel pannello
        if (puntato != null && OVRInput.GetDown(OVRInput.RawButton.A))
        {
            Debug.Log("[QR] A sulla X di " + puntato);
            RimuoviPannello(puntato);
        }
        // Grilletto lontano dalle X: comando ON/OFF al pannello puntato
        else if (puntato == null && OVRInput.GetDown(OVRInput.RawButton.RIndexTrigger))
        {
            ComandaPannelloPuntato(r);
        }
    }

    // Sceglie il pannello più vicino alla direzione del raggio (entro 15 gradi) e gli fa inviare il comando
    void ComandaPannelloPuntato(Ray r)
    {
        GameObject scelto = null;
        float angoloMigliore = 15f;
        foreach (GameObject pannello in pannelliCreati.Values)
        {
            if (pannello == null) continue;
            float angolo = Vector3.Angle(r.direction, pannello.transform.position - r.origin);
            if (angolo < angoloMigliore) { angoloMigliore = angolo; scelto = pannello; }
        }

        if (scelto == null)
        {
            Debug.Log("[QR] Grilletto premuto ma nessun pannello puntato");
            return;
        }

        PannelloMqtt dati = scelto.GetComponentInChildren<PannelloMqtt>();
        if (dati != null)
        {
            Debug.Log("[QR] Grilletto su " + scelto.name);
            dati.InviaComando();
        }
    }

    // La X puntata diventa rossa e più grande, le altre tornano normali
    void Evidenzia(TextMeshPro x)
    {
        if (xEvidenziata == x) return;
        if (xEvidenziata != null) { xEvidenziata.color = new Color(1f, 1f, 1f, 0.8f); xEvidenziata.fontSize = 0.6f; }
        xEvidenziata = x;
        if (xEvidenziata != null) { xEvidenziata.color = new Color(1f, 0.25f, 0.25f); xEvidenziata.fontSize = 0.8f; }
    }

    void RimuoviPannello(string contenuto)
    {
        if (!pannelliCreati.TryGetValue(contenuto, out GameObject pannello)) return;

        // Togliamo la sua X dall'elenco dei pulsanti
        Collider daTogliere = null;
        foreach (var coppia in pulsantiX) if (coppia.Value == contenuto) daTogliere = coppia.Key;
        if (daTogliere != null) pulsantiX.Remove(daTogliere);
        xEvidenziata = null;

        // Distruggere il pannello elimina anche la sua ancora e la X (che è sua figlia)
        Destroy(pannello);
        pannelliCreati.Remove(contenuto);
        Debug.Log("[QR] Pannello rimosso: " + contenuto);

        // L'app "dimentica" il QR: al prossimo avvio tornerà a fare la domanda
        qrConfermati.Remove(contenuto);
        SalvaQrConfermati();

        // Il QR torna "libero": dopo la pausa, se lo guardi di nuovo, ricompare la domanda
        qrPerContenuto.TryGetValue(contenuto, out MRUKTrackable qr);
        MettiInPausa(contenuto, qr);
    }

    // Crea la X in alto a destra del pannello, con un piccolo collider per poterla colpire col raggio
    Transform AggiungiPulsanteX(GameObject pannello, string contenuto)
    {
        Transform t = pannello.transform;
        GameObject oggetto = new GameObject("PulsanteX");
        oggetto.transform.position = t.position + t.right * xVersoDestra + t.up * xVersoAlto - t.forward * 0.01f;
        oggetto.transform.rotation = t.rotation;
        oggetto.transform.SetParent(t, true); // figlio del pannello: si muove e sparisce con lui

        TextMeshPro x = oggetto.AddComponent<TextMeshPro>();
        x.text = "<b>X</b>";
        x.fontSize = 0.6f;
        x.alignment = TextAlignmentOptions.Center;
        x.color = new Color(1f, 1f, 1f, 0.8f);
        x.rectTransform.sizeDelta = new Vector2(0.06f, 0.06f);

        // Collider di 6 x 6 cm (sottile): è quello che il raggio deve colpire
        BoxCollider area = oggetto.AddComponent<BoxCollider>();
        area.size = new Vector3(0.06f, 0.06f, 0.01f);
        pulsantiX[area] = contenuto;
        return oggetto.transform;
    }

    // Rimette il QR tra quelli da chiedere, ma solo dopo "pausaDomanda" secondi
    void MettiInPausa(string contenuto, MRUKTrackable qr)
    {
        pausaFinoA[contenuto] = Time.time + pausaDomanda;
        if (qr != null && !inAttesa.Contains(qr)) inAttesa.Add(qr);
    }

    // Legge l'elenco salvato, es. "scrivania1,scrivania2" -> { scrivania1, scrivania2 }
    void CaricaQrConfermati()
    {
        string salvato = PlayerPrefs.GetString(chiaveSalvataggio, "");
        foreach (string contenuto in salvato.Split(','))
            if (contenuto.Length > 0) qrConfermati.Add(contenuto);
        Debug.Log("[QR] QR confermati in memoria: " + (salvato.Length > 0 ? salvato : "nessuno"));
    }

    // Scrive l'elenco nel visore; PlayerPrefs.Save() lo rende definitivo subito
    void SalvaQrConfermati()
    {
        PlayerPrefs.SetString(chiaveSalvataggio, string.Join(",", qrConfermati));
        PlayerPrefs.Save();
    }

    // Quale macchina corrisponde al QR: si usa il numero finale del testo.
    // "scrivania1" -> "macchina1", "scrivania2" -> "macchina2"; senza numero -> "macchina1".
    string MacchinaDelQr(string contenuto)
    {
        int inizioNumero = contenuto.Length;
        while (inizioNumero > 0 && char.IsDigit(contenuto[inizioNumero - 1])) inizioNumero--;
        string numero = contenuto.Substring(inizioNumero);
        return "macchina" + (numero.Length > 0 ? numero : "1");
    }

    // "scrivania1" -> "Scrivania 1": maiuscola iniziale e uno spazio prima del numero finale
    string NomeLeggibile(string contenuto)
    {
        int inizioNumero = contenuto.Length;
        while (inizioNumero > 0 && char.IsDigit(contenuto[inizioNumero - 1])) inizioNumero--;

        string parola = contenuto.Substring(0, inizioNumero);
        string numero = contenuto.Substring(inizioNumero);
        if (parola.Length > 0) parola = char.ToUpper(parola[0]) + parola.Substring(1);

        return (numero.Length > 0 && parola.Length > 0) ? parola + " " + numero : parola + numero;
    }

    // Rotazione che tiene l'oggetto dritto e lo gira verso l'utente (solo rotazione orizzontale)
    Quaternion RotazioneVersoUtente(Vector3 posizione)
    {
        Vector3 verso = posizione - testa.position;
        verso.y = 0;
        if (verso.sqrMagnitude < 0.0001f) verso = testa.forward; // caso limite: testa proprio sopra
        return Quaternion.LookRotation(verso.normalized, Vector3.up);
    }

    void OnDestroy()
    {
        // Quando lo script viene distrutto, smettiamo di ascoltare l'evento
        if (MRUK.Instance != null)
            MRUK.Instance.SceneSettings.TrackableAdded.RemoveListener(QuandoTrovaTrackable);
        domandaAperta = false;
    }
}
