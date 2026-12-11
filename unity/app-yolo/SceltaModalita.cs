// Scena di menu dell'app (versione 2, 11 dicembre).
// L'app è divisa in tre scene separate, come si fa nei progetti professionali:
//   Scena_Menu  -> questo menu (prima scena dell'app)
//   Scena_YOLO  -> solo il riconoscimento degli oggetti
//   Scena_QR    -> solo i pannelli ancorati ai QR
// Ogni modalità vive nella sua scena: quando ne apri una, l'altra non esiste proprio,
// quindi non possono disturbarsi (né tasti, né telecamera, né risorse).
//   A = Riconoscere gli oggetti (YOLO)     B = Pannelli delle postazioni (QR)

using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public class SceltaModalita : MonoBehaviour
{
    // --- Da collegare nell'Inspector ---
    public Transform testa;              // Camera Rig > TrackingSpace > CenterEyeAnchor
    public Material materialeSfondo;     // es. SfondoPannello
    public string scenaYolo = "Scena_YOLO";
    public string scenaQr = "Scena_QR";

    TextMeshPro testoMenu;
    bool sceltaFatta = false;

    void Start()
    {
        GameObject oggetto = new GameObject("MenuModalita");
        testoMenu = oggetto.AddComponent<TextMeshPro>();
        testoMenu.text =
            "<size=130%><b>Smart Factory XR</b></size>\n"
          + "<color=#BBBBBB>Cosa vuoi fare?</color>\n\n"
          + "<color=#7CFC00><b>A</b></color>   <b>Riconoscere gli oggetti</b>\n"
          + "<size=80%><color=#BBBBBB>il visore riconosce gli oggetti intorno a te</color></size>\n\n"
          + "<color=#7CFC00><b>B</b></color>   <b>Pannelli delle postazioni</b>\n"
          + "<size=80%><color=#BBBBBB>guarda il QR di una scrivania per vedere la sua macchina</color></size>\n\n"
          + "<size=75%><color=#999999>In ogni momento: Y per tornare a questo menu</color></size>";
        testoMenu.fontSize = 0.3f;
        testoMenu.alignment = TextAlignmentOptions.Center;
        testoMenu.rectTransform.sizeDelta = new Vector2(0.9f, 0.62f);

        if (materialeSfondo != null)
        {
            GameObject sfondo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(sfondo.GetComponent<Collider>());
            sfondo.GetComponent<Renderer>().material = materialeSfondo;
            sfondo.transform.SetParent(oggetto.transform, false);
            sfondo.transform.localPosition = new Vector3(0f, 0f, 0.005f);
            sfondo.transform.localScale = new Vector3(0.98f, 0.7f, 1f);
        }
    }

    void Update()
    {
        if (sceltaFatta) return;
        SeguiLoSguardo();

        if (OVRInput.GetDown(OVRInput.RawButton.A)) Apri(scenaYolo);
        else if (OVRInput.GetDown(OVRInput.RawButton.B)) Apri(scenaQr);
    }

    void Apri(string scena)
    {
        sceltaFatta = true;                  // evita doppi caricamenti se il tasto resta premuto
        testoMenu.text = "<b>Caricamento...</b>";
        Debug.Log("[Menu] Apro la scena " + scena);
        SceneManager.LoadScene(scena);
    }

    // Il menu sta un metro davanti all'utente, all'altezza degli occhi, e lo guarda sempre
    void SeguiLoSguardo()
    {
        if (testa == null) return;
        Vector3 avanti = testa.forward; avanti.y = 0;
        if (avanti.sqrMagnitude < 0.0001f) avanti = Vector3.forward;
        Vector3 posizione = testa.position + avanti.normalized * 1.0f;

        Transform t = testoMenu.transform;
        t.position = Vector3.Lerp(t.position, posizione, 0.1f);
        t.rotation = Quaternion.LookRotation(t.position - testa.position);
    }
}
