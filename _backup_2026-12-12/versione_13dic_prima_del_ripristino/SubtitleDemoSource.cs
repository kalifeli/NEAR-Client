using System;
using System.Collections;
using System.Text;
using UnityEngine;

// Simula una trascrizione che arriva dal server con solo testo confermato:
// a ogni aggiornamento il testo si allunga di qualche parola, senza mai
// modificare le parole già inviate.
public class SubtitleDemoSource : MonoBehaviour
{
    [SerializeField]
    private SubtitlesDisplay subtitlesDisplay;

    [SerializeField, Min(0.1f), Tooltip("Secondi tra un aggiornamento e il successivo (sul server: 1 s)")]
    private float intervalSeconds = 1f;

    [SerializeField, Min(1), Tooltip("Parole aggiunte a ogni aggiornamento")]
    private int wordsPerStep = 3;

    [SerializeField, Min(0f), Tooltip("Pausa dopo la fine del testo, prima di ricominciare")]
    private float pauseBeforeRestartSeconds = 8f;

    [SerializeField]
    private bool repeat = true;

    [SerializeField, TextArea(3, 8)]
    private string demoTranscript =
        "Prima di tornare a casa passo al supermercato. Servono il pane, il latte " +
        "e un po' di frutta per domani. Se ti viene in mente qualcos'altro, mandami " +
        "un messaggio. Più tardi possiamo prendere un caffè al bar vicino alla " +
        "stazione, così mi racconti com'è andata la riunione di oggi.";

    private void Start()
    {
        if (subtitlesDisplay == null)
        {
            Debug.LogError("[SubtitleDemoSource] SubtitlesDisplay non assegnato.");
            enabled = false;
            return;
        }

        StartCoroutine(SimulateConfirmedTranscription());
    }

    private IEnumerator SimulateConfirmedTranscription()
    {
        string[] words = demoTranscript.Split(
            (char[])null,
            StringSplitOptions.RemoveEmptyEntries
        );

        do
        {
            // Come all'inizio di una nuova sessione reale.
            subtitlesDisplay.ClearSubtitle();

            StringBuilder confirmed = new StringBuilder();

            for (int i = 0; i < words.Length; i += wordsPerStep)
            {
                int end = Mathf.Min(i + wordsPerStep, words.Length);

                for (int j = i; j < end; j++)
                {
                    if (confirmed.Length > 0)
                    {
                        confirmed.Append(' ');
                    }
                    confirmed.Append(words[j]);
                }

                // Si passa sempre il testo intero, come fa il server.
                subtitlesDisplay.ShowSubtitle(confirmed.ToString());

                yield return new WaitForSeconds(intervalSeconds);
            }

            // L'interlocutore ha smesso di parlare: l'ultima pagina resta visibile.
            yield return new WaitForSeconds(pauseBeforeRestartSeconds);
        }
        while (repeat);
    }
}