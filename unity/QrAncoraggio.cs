// Ancoraggio con QR code, con conferma dell'utente.
// Quando il visore riconosce un QR (es. "scrivania1"), sopra il codice compare una domanda:
//   "QR riconosciuto: scrivania1 - Vuoi ancorare il pannello qui?  A = Sì   B = No"
// Con A il pannello viene creato sopra il QR e fissato con una spatial anchor; con B la domanda sparisce.
// Per togliere un pannello: punta il controller destro sulla X in alto a destra del pannello e premi A.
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
    public Transform controllerDestro;   // Camera Rig > TrackingSpace > RightHandAnchor > RightControllerAnchor
    public float pausaDomanda = 10f;     // dopo un "No" o una rimozione, secondi prima di richiedere

    // Posizione della X rispetto al centro del pannello, in metri (destra, alto).
    // Se la X non cade nell'angolo del tuo pannello, regola questi due valori dall'Inspector.
    public float xVersoDestra = 0.22f;
    public float xVersoAlto = 0.14f;

    // Letto da PosaSuSuperficie: mentre c'è una domanda aperta (o appena chiusa), il tasto A
    // serve a rispondere e non deve posare un pannello sulla superficie.
    public static bool Occupato => domandaAperta || Time.frameCount == frameUltimaRisposta;
    static bool domandaAperta = false;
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

    // QR confermati con "A = Sì": restano salvati nel visore anche dopo la chiusura dell'app
    const string chiaveSalvataggio = "QrConfermati";
    readonly HashSet<string> qrConfermati = new HashSet<string>();

    void Start()
    {
        CaricaQrConfermati();

        // Ci "iscriviamo" all'evento di MRUK che scatta quando compare un nuovo oggetto tracciato
        MRUK.Instance.SceneSettings.TrackableAdded.AddListener(QuandoTrovaTrackable);
        Debug.Log("[QR] QrAncoraggio avviato: in ascolto dei QR");

        // Raggio dal controller, per vedere dove si punta quando si vuole premere una X
        raggio = new GameObject("RaggioController").AddComponent<LineRenderer>();
        raggio.positionCount = 2;
        raggio.startWidth = 0.004f;
        raggio.endWidth = 0.001f;
        if (materialeCubetto != null) raggio.material = materialeCubetto;
        raggio.enabled = false;
    }

    void QuandoTrovaTrackable(MRUKTrackable trackable)
    {
        Debug.Log("[QR] Trackable segnalato da MRUK, tipo: " + trackable.TrackableType);

        // MRUK traccia anche altri oggetti (es. tastiere): teniamo solo i QR code
        if (trackable.TrackableType != OVRAnchor.TrackableType.QRCode) return;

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
        if (domandaAperta)
        {
            raggio.enabled = false; // durante la domanda A serve a rispondere, non a premere la X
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
        testoDomanda.text = "QR riconosciuto: <b>" + NomeLeggibile(contenuto) + "</b>\n"
                          + "Vuoi ancorare qui il pannello di " + NomeLeggibile(contenuto) + "?\n"
                          + "<color=#7CFC00>A = Sì</color>     <color=#FF6060>B = No</color>";
        testoDomanda.fontSize = 0.3f;                        // dimensione adatta alla scala del mondo (metri)
        testoDomanda.alignment = TextAlignmentOptions.Center;
        testoDomanda.rectTransform.sizeDelta = new Vector2(0.6f, 0.2f); // riquadro di 60 x 20 cm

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

        // A = Sì: creiamo il pannello sopra il QR
        if (OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.RTouch))
        {
            CreaPannello(qrDellaDomanda, contenutoDellaDomanda);
            qrConfermati.Add(contenutoDellaDomanda);   // da ora in poi niente domanda per questo QR
            SalvaQrConfermati();
            ChiudiDomanda();
        }
        // B = No: la domanda sparisce e ricompare solo dopo una pausa, se il QR è ancora lì
        else if (OVRInput.GetDown(OVRInput.Button.Two, OVRInput.Controller.RTouch))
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
        frameUltimaRisposta = Time.frameCount; // in questo frame il tasto A è "già usato"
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
        }

        // L'ancora fissa il pannello al mondo reale in quel punto
        pannello.AddComponent<OVRSpatialAnchor>();
        pannelliCreati[contenuto] = pannello;
        AggiungiPulsanteX(pannello, contenuto);

        Debug.Log("[QR] Pannello ancorato al QR: " + contenuto + " (dati di " + MacchinaDelQr(contenuto) + ")");
    }

    // Raggio dal controller destro: se colpisce una X la evidenzia, e con A rimuove quel pannello
    void ControllaPulsantiX()
    {
        // Raggio visibile solo se c'è almeno un pannello da poter rimuovere
        raggio.enabled = pannelliCreati.Count > 0 && controllerDestro != null;
        if (!raggio.enabled) { Evidenzia(null); return; }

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

        raggio.SetPosition(0, r.origin);
        raggio.SetPosition(1, fineRaggio);

        // A mentre si punta una X: rimuoviamo quel pannello
        if (puntato != null && OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.RTouch))
        {
            frameUltimaRisposta = Time.frameCount; // questo A non deve posare altri pannelli
            RimuoviPannello(puntato);
        }

        // Grilletto: comando ON/OFF solo al pannello verso cui punta il raggio
        if (OVRInput.GetDown(OVRInput.RawButton.RIndexTrigger))
            ComandaPannelloPuntato(r);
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
    void AggiungiPulsanteX(GameObject pannello, string contenuto)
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
