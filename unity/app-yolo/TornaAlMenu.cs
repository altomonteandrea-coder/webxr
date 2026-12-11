// Da mettere nelle scene Scena_YOLO e Scena_QR: con Y (controller sinistro) si torna al menu.
// Caricando la scena del menu, la scena attuale viene chiusa del tutto.

using UnityEngine;
using UnityEngine.SceneManagement;

public class TornaAlMenu : MonoBehaviour
{
    public string scenaMenu = "Scena_Menu";

    void Update()
    {
        if (OVRInput.GetDown(OVRInput.RawButton.Y))
        {
            Debug.Log("[Menu] Ritorno al menu");
            SceneManager.LoadScene(scenaMenu);
        }
    }
}
