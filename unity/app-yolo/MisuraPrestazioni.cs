// Strumento per il benchmark di YOLO sul visore.
// Versione 3 (11 dicembre): ogni secondo scrive la misura anche nel LOG di Unity (riga "[Benchmark]"),
// così i dati si raccolgono dal PC con:  adb logcat -s Unity > benchmark_cpu.txt
// Dopo 60 secondi scrive una riga "[Benchmark] FINALE" con le medie dell'intera prova.
// Mostra in un angolo del campo visivo: FPS, tempo medio di un'inferenza, inferenze al secondo,
// oggetti riconosciuti. Ogni secondo scrive una riga in un file CSV sul visore, da scaricare con:
//   adb pull /sdcard/Android/data/com.unirc.yolotest/files/ C:\Users\arts\Desktop\benchmark
//
// Il tempo di inferenza arriva dal sample di YOLO: in SentisInferenceRunManager.RunInference()
// si aggiungono due righe che chiamano MisuraPrestazioni.RegistraInferenza(...).
// Il tempo misurato è "da quando l'immagine entra nel modello a quando i risultati sono pronti",
// comprese le attese tra un fotogramma e l'altro: è il ritardo reale vissuto dall'utente.

using System.IO;
using TMPro;
using UnityEngine;

public class MisuraPrestazioni : MonoBehaviour
{
    // --- Da collegare nell'Inspector ---
    public Transform testa;              // Camera Rig > TrackingSpace > CenterEyeAnchor
    public string nomeProva = "cpu";     // finisce nel nome del file, es. "cpu", "gpu", "distanza_1m"

    // Dati che arrivano dal sample (static: li può chiamare da qualsiasi script)
    static float sommaMs;
    static int inferenzeNelSecondo;
    static int ultimiOggetti;

    public static void RegistraInferenza(float millisecondi, int oggetti)
    {
        sommaMs += millisecondi;
        inferenzeNelSecondo++;
        ultimiOggetti = oggetti;
    }

    TextMeshPro testo;
    StreamWriter file;
    float inizio;
    float tempoNelSecondo;
    int fotogrammiNelSecondo;

    // Totali dall'avvio, per le medie della prova
    int fotogrammiTotali;
    float msTotali;
    int inferenzeTotali;
    int secondiCampionati;
    float sommaOggetti;
    bool finaleScritto;                  // la riga FINALE si scrive una volta sola
    public float durataProva = 60f;      // dopo quanti secondi scrivere la riga FINALE

    void Start()
    {
        // Testo piccolo in basso a sinistra del campo visivo, figlio della testa così la segue
        GameObject oggetto = new GameObject("TestoPrestazioni");
        testo = oggetto.AddComponent<TextMeshPro>();
        testo.fontSize = 0.12f;
        testo.alignment = TextAlignmentOptions.Left;
        testo.rectTransform.sizeDelta = new Vector2(0.45f, 0.25f);
        if (testa != null)
        {
            oggetto.transform.SetParent(testa, false);
            oggetto.transform.localPosition = new Vector3(-0.25f, -0.2f, 0.8f);
        }

        // File CSV: una riga al secondo
        string nome = "benchmark_" + nomeProva + "_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".csv";
        string percorso = Path.Combine(Application.persistentDataPath, nome);
        file = new StreamWriter(percorso);
        file.WriteLine("secondi;fps;inferenza_ms_media;inferenze_al_secondo;oggetti");
        Debug.Log("[Benchmark] Scrivo su " + percorso);
        inizio = Time.realtimeSinceStartup;
    }

    void Update()
    {
        fotogrammiNelSecondo++;
        tempoNelSecondo += Time.unscaledDeltaTime;
        if (tempoNelSecondo < 1f) return;

        // Un secondo è passato: calcoliamo le medie e ripartiamo da zero
        float fps = fotogrammiNelSecondo / tempoNelSecondo;
        float msMedi = inferenzeNelSecondo > 0 ? sommaMs / inferenzeNelSecondo : 0f;
        float inferenzeAlSecondo = inferenzeNelSecondo / tempoNelSecondo;
        float secondi = Time.realtimeSinceStartup - inizio;

        // Accumuliamo per le medie dell'intera prova
        fotogrammiTotali += fotogrammiNelSecondo;
        msTotali += sommaMs;
        inferenzeTotali += inferenzeNelSecondo;
        secondiCampionati++;
        sommaOggetti += ultimiOggetti;

        float fpsMedio = fotogrammiTotali / secondi;
        float msMedioTot = inferenzeTotali > 0 ? msTotali / inferenzeTotali : 0f;
        float infSecMedio = inferenzeTotali / secondi;
        float oggettiMedi = sommaOggetti / secondiCampionati;

        testo.text = $"<b>Ora</b>  FPS {fps:0} | {msMedi:0} ms | {inferenzeAlSecondo:0.0}/s | oggetti {ultimiOggetti}\n"
                   + $"<b>Media {secondi:0} s</b>\nFPS {fpsMedio:0.0}\nInferenza {msMedioTot:0} ms\n{infSecMedio:0.0} inferenze/s\nOggetti {oggettiMedi:0.0}"
                   + (finaleScritto ? "\n<color=#00ff00>Prova completata</color>" : "");
        file.WriteLine($"{secondi:0};{fps:0.0};{msMedi:0.0};{inferenzeAlSecondo:0.00};{ultimiOggetti}");
        file.Flush(); // scriviamo subito, così i dati non si perdono se l'app si chiude

        // Stessa riga nel log: secondi;fps;ms;inferenze/s;oggetti
        Debug.Log($"[Benchmark] {nomeProva};{secondi:0};{fps:0.0};{msMedi:0.0};{inferenzeAlSecondo:0.00};{ultimiOggetti}");

        // Dopo la durata della prova, una riga riassuntiva con le medie
        if (!finaleScritto && secondi >= durataProva)
        {
            finaleScritto = true;
            Debug.Log($"[Benchmark] FINALE {nomeProva};secondi {secondi:0};FPS {fpsMedio:0.0};inferenza_ms {msMedioTot:0.0};inferenze_s {infSecMedio:0.00};oggetti {oggettiMedi:0.0}");
        }

        fotogrammiNelSecondo = 0;
        tempoNelSecondo = 0f;
        sommaMs = 0f;
        inferenzeNelSecondo = 0;
    }

    void OnDestroy()
    {
        file?.Close();
    }
}
