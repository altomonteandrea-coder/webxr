// Posa del pannello sulle superfici reali della stanza (Space Setup + MRUK).
// Dal controller destro parte un raggio: se colpisce un tavolo, il pavimento o una parete,
// compare un mirino; premendo A il pannello viene creato lì e ancorato con una spatial anchor.

using Meta.XR.MRUtilityKit;
using UnityEngine;

public class PosaSuSuperficie : MonoBehaviour
{
    // --- Da collegare nell'Inspector ---
    public GameObject prefabPannello;   // il prefab "Pannello" (testo + sfondo + PannelloMqtt)
    public Transform controllerDestro;  // Camera Rig > TrackingSpace > RightHandAnchor > RightControllerAnchor
    public Transform testa;             // Camera Rig > TrackingSpace > CenterEyeAnchor
    public float distanzaMassima = 5f;  // fino a quanti metri cerca una superficie
    public Material materialeMirino;    // materiale URP Unlit per il mirino (senza, nel build appare magenta)

    GameObject mirino;                  // pallino che mostra dove verrà posato il pannello
    Vector3 puntoColpito;               // punto della superficie colpito dal raggio
    Vector3 normale;                    // direzione "uscente" dalla superficie in quel punto
    bool superficieTrovata;
    MRUKAnchor oggettoColpito;          // l'oggetto della stanza colpito (tavolo, parete, pavimento...)
    Renderer coloreMirino;              // serve per cambiare il colore del mirino

    void Start()
    {
        // Mirino: una piccola sfera di 2 cm, senza collider (non deve bloccare il raggio)
        mirino = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        mirino.transform.localScale = Vector3.one * 0.05f;
        Destroy(mirino.GetComponent<Collider>());
        coloreMirino = mirino.GetComponent<Renderer>();
        if (materialeMirino != null) coloreMirino.material = materialeMirino;
        mirino.SetActive(false);
    }

    void Update()
    {
        superficieTrovata = false;

        // La stanza caricata da MRUK (null finché la scena non è pronta)
        MRUKRoom stanza = MRUK.Instance != null ? MRUK.Instance.GetCurrentRoom() : null;
        if (stanza != null)
        {
            // Raggio che parte dal controller destro e va nella direzione in cui punta
            Ray raggio = new Ray(controllerDestro.position, controllerDestro.forward);
            if (stanza.Raycast(raggio, distanzaMassima, out RaycastHit hit, out MRUKAnchor superficie))
            {
                superficieTrovata = true;
                puntoColpito = hit.point;
                normale = hit.normal;
                oggettoColpito = superficie;
            }
        }

        // Il mirino si vede solo quando il raggio colpisce qualcosa
        mirino.SetActive(superficieTrovata);
        if (superficieTrovata)
        {
            mirino.transform.position = puntoColpito;
            coloreMirino.material.color = ColorePerOggetto(oggettoColpito);
        }

        // Se c'è una domanda del QR aperta, A serve a rispondere "Sì": qui non posiamo niente
        if (QrAncoraggio.Occupato) return;

        // Pulsante A del controller destro: posa il pannello
        if (superficieTrovata && OVRInput.GetDown(OVRInput.Button.One, OVRInput.Controller.RTouch))
            PosaPannello();
    }

    void PosaPannello()
    {
        Vector3 posizione;
        Quaternion rotazione;

        if (normale.y > 0.7f)
        {
            // Superficie orizzontale (tavolo, pavimento): il pannello sta in piedi
            // 15 cm sopra il piano e ruota attorno all'asse verticale per guardare l'utente
            posizione = puntoColpito + Vector3.up * 0.15f;
            Vector3 verso = posizione - testa.position;
            verso.y = 0;
            rotazione = Quaternion.LookRotation(verso.normalized, Vector3.up);
        }
        else
        {
            // Parete: il pannello si appoggia piatto contro il muro, 1 cm davanti
            posizione = puntoColpito + normale * 0.01f;
            rotazione = Quaternion.LookRotation(-normale, Vector3.up);
        }

        // Crea il pannello e lo ancora al mondo reale
        GameObject pannello = Instantiate(prefabPannello, posizione, rotazione);
        pannello.AddComponent<OVRSpatialAnchor>();

        // L'etichetta viene dallo Space Setup: TABLE, FLOOR, WALL_FACE, COUCH...
        Debug.Log("Pannello posato su " + oggettoColpito.Label);
    }

    // Colore del mirino in base al tipo di oggetto riconosciuto dalla stanza
    Color ColorePerOggetto(MRUKAnchor oggetto)
    {
        if (oggetto == null) return Color.white;
        if (oggetto.HasAnyLabel(MRUKAnchor.SceneLabels.TABLE)) return Color.green;
        if (oggetto.HasAnyLabel(MRUKAnchor.SceneLabels.WALL_FACE)) return Color.blue;
        if (oggetto.HasAnyLabel(MRUKAnchor.SceneLabels.FLOOR)) return Color.yellow;
        return Color.white;
    }
}
