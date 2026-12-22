// OffloadingEdge.cs - invia il fotogramma al server YOLO sul PC del laboratorio
// e restituisce i riquadri nello stesso formato usato dal sample Meta.
// Se il server non risponde entro il timeout, UltimaRiuscita resta false
// e SentisInferenceRunManager esegue YOLO sul visore (fallback).
//
// Strategia "SempreServer": prova il server a ogni fotogramma (comportamento della prima versione).
// Strategia "Adattiva": tiene la media degli ultimi tempi del server; se diventa piu' lenta
// di YOLO sul visore passa al visore, e ogni pochi secondi riprova il server con un solo
// fotogramma. Se il server e' tornato veloce, riprende l'offloading.

using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace PassthroughCameraSamples.MultiObjectDetection
{
    public class OffloadingEdge : MonoBehaviour
    {
        [Header("Offloading edge")]
        [Tooltip("Spuntato = YOLO sul PC; tolto = YOLO sul visore")]
        public bool Attivo = true;
        [SerializeField] private string m_indirizzoServer = "192.168.87.150";   // IP del PC: controllare con ipconfig
        [SerializeField] private int m_porta = 8085;
        [SerializeField, Range(10, 100)] private int m_qualitaJpeg = 75;
        [SerializeField] private int m_lato = 640;
        [Tooltip("Oltre questo tempo si rinuncia e si usa il visore")]
        [SerializeField] private int m_timeoutMs = 500;

        public enum Strategia { SempreServer, Adattiva }

        [Header("Strategia")]
        [SerializeField] private Strategia m_strategia = Strategia.Adattiva;
        [Tooltip("Tempo tipico di YOLO sul visore (dal benchmark): se il server e' piu' lento, conviene il visore")]
        [SerializeField] private float m_msVisore = 220f;
        [Tooltip("Quanto restare sul visore prima di riprovare il server")]
        [SerializeField] private float m_secondiPrimaDiRiprovare = 5f;

        // Stato della strategia adattiva
        private float m_mediaServerMs;
        private bool m_haMedia;
        private bool m_suVisore;
        private float m_prossimoTentativo;

        // Esito e misure dell'ultima richiesta (leggibili da altri script, es. il pannello)
        public bool UltimaRiuscita { get; private set; }
        public float MsTotale { get; private set; }
        public float MsCodifica { get; private set; }
        public float MsRete { get; private set; }
        public float MsServer { get; private set; }
        public int ByteInviati { get; private set; }

        private RenderTexture m_rt;
        private Texture2D m_tex;

        // Forma del JSON che risponde il server
        [System.Serializable]
        private class Oggetto
        {
            public int id;
            public string classe;
            public float confidenza, x, y, w, h;
        }

        [System.Serializable]
        private class Risposta
        {
            public Oggetto[] oggetti;
            public float ms_inferenza;
            public float ms_server;
            public int byte_ricevuti;
        }

        private void Awake()
        {
            m_rt = new RenderTexture(m_lato, m_lato, 0);
            m_tex = new Texture2D(m_lato, m_lato, TextureFormat.RGB24, false);
        }

        private void OnDestroy()
        {
            if (m_rt != null) m_rt.Release();
            if (m_tex != null) Destroy(m_tex);
        }

        // confidenze (facoltativo): riempita con la confidenza di ogni oggetto, nello stesso ordine
        // di rilevamenti (Modifica tesi, 22 dicembre: serve a PubblicaRilevamenti / MongoDB)
        public IEnumerator Rileva(Texture immagine, Vector2Int inputSize,
                                  List<(int classId, Vector4 boundingBox)> rilevamenti,
                                  List<float> confidenze = null)
        {
            UltimaRiuscita = false;

            // Strategia adattiva: se siamo sul visore e non e' ancora ora di riprovare,
            // non si invia niente e il Run Manager usa YOLO sul visore
            bool tentativo = m_strategia == Strategia.Adattiva && m_suVisore;
            if (tentativo && Time.time < m_prossimoTentativo)
            {
                yield break;
            }

            var cronometro = Stopwatch.StartNew();

            // 1. Ridimensiona a 640x640 (come fa Sentis sul visore) e comprime in JPEG
            Graphics.Blit(immagine, m_rt);
            var precedente = RenderTexture.active;
            RenderTexture.active = m_rt;
            m_tex.ReadPixels(new Rect(0, 0, m_lato, m_lato), 0, 0);
            RenderTexture.active = precedente;
            byte[] jpeg = m_tex.EncodeToJPG(m_qualitaJpeg);
            float msCodifica = (float)cronometro.Elapsed.TotalMilliseconds;

            // 2. Invia il JPEG al server e aspetta la risposta, al massimo m_timeoutMs
            string url = $"http://{m_indirizzoServer}:{m_porta}/rileva";
            using var richiesta = new UnityWebRequest(url, "POST");
            richiesta.uploadHandler = new UploadHandlerRaw(jpeg);
            richiesta.downloadHandler = new DownloadHandlerBuffer();
            richiesta.SetRequestHeader("Content-Type", "image/jpeg");

            var invio = richiesta.SendWebRequest();
            while (!invio.isDone)
            {
                if (cronometro.Elapsed.TotalMilliseconds - msCodifica > m_timeoutMs)
                {
                    richiesta.Abort();
                    Debug.Log($"[Edge] timeout dopo {m_timeoutMs} ms: inferenza sul visore");
                    AggiornaStrategia(msCodifica + m_timeoutMs, tentativo);
                    yield break;
                }
                yield return null;
            }

            if (richiesta.result != UnityWebRequest.Result.Success)
            {
                Debug.Log($"[Edge] errore ({richiesta.error}): inferenza sul visore");
                AggiornaStrategia(msCodifica + m_timeoutMs, tentativo);
                yield break;
            }

            float msRichiesta = (float)cronometro.Elapsed.TotalMilliseconds - msCodifica;
            var risposta = JsonUtility.FromJson<Risposta>(richiesta.downloadHandler.text);

            // 3. Converte i riquadri nel formato del sample:
            //    (sinistra, alto, destra, basso) in pixel dell'immagine 640x640
            rilevamenti.Clear();
            if (confidenze != null) confidenze.Clear();
            if (risposta.oggetti != null)
            {
                foreach (var o in risposta.oggetti)
                {
                    float x1 = o.x * inputSize.x;
                    float y1 = o.y * inputSize.y;
                    float x2 = (o.x + o.w) * inputSize.x;
                    float y2 = (o.y + o.h) * inputSize.y;
                    rilevamenti.Add((o.id, new Vector4(x1, y1, x2, y2)));
                    if (confidenze != null) confidenze.Add(o.confidenza);
                }
            }

            // 4. Misure: la rete e' il tempo della richiesta meno il lavoro del server
            MsCodifica = msCodifica;
            MsServer = risposta.ms_server;
            MsRete = msRichiesta - risposta.ms_server;
            MsTotale = (float)cronometro.Elapsed.TotalMilliseconds;
            ByteInviati = jpeg.Length;
            UltimaRiuscita = true;
            AggiornaStrategia(MsTotale, tentativo);

            // Riga per il log: totale;codifica;rete;server;inferenza;byte;oggetti
            Debug.Log($"[Edge] {MsTotale:F1};{MsCodifica:F1};{MsRete:F1};{MsServer:F1};" +
                      $"{risposta.ms_inferenza:F1};{ByteInviati};{rilevamenti.Count}");
        }

        // Decide se continuare col server o passare al visore (solo con la strategia Adattiva)
        private void AggiornaStrategia(float msTotale, bool tentativo)
        {
            if (m_strategia != Strategia.Adattiva) return;

            if (tentativo)
            {
                // Eravamo sul visore e abbiamo riprovato il server con un fotogramma.
                // Si torna al server solo se e' chiaramente piu' veloce (80% del visore),
                // cosi' non si salta avanti e indietro quando i tempi sono simili.
                if (msTotale < m_msVisore * 0.8f)
                {
                    m_suVisore = false;
                    m_mediaServerMs = msTotale;
                    Debug.Log($"[Adattivo] server di nuovo veloce ({msTotale:F0} ms): torno al server");
                }
                else
                {
                    m_prossimoTentativo = Time.time + m_secondiPrimaDiRiprovare;
                    Debug.Log($"[Adattivo] server ancora lento ({msTotale:F0} ms): resto sul visore");
                }
                return;
            }

            // Media mobile: l'ultimo tempo pesa il 30%, la storia il 70%
            m_mediaServerMs = m_haMedia ? 0.7f * m_mediaServerMs + 0.3f * msTotale : msTotale;
            m_haMedia = true;

            if (m_mediaServerMs > m_msVisore)
            {
                m_suVisore = true;
                m_prossimoTentativo = Time.time + m_secondiPrimaDiRiprovare;
                Debug.Log($"[Adattivo] server lento (media {m_mediaServerMs:F0} ms > visore {m_msVisore:F0} ms): passo al visore");
            }
        }
    }
}
