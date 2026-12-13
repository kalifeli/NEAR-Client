using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

public class SubtitlesDisplay : MonoBehaviour
{
    [SerializeField]
    private TMP_Text subtitleText;

    [SerializeField, Min(1f)]
    private float minimumReadingSeconds = 6f;

    [SerializeField, Min(0.1f)]
    private float secondsPerWord = 0.55f;

    [Header("Stabilità del testo")]
    [SerializeField, Tooltip(
        "LocalAgreement: una parola viene mostrata solo quando due aggiornamenti " +
        "consecutivi del server concordano; una volta mostrata non cambia più. " +
        "Disattivato: ogni aggiornamento sostituisce tutto il testo.")]
    private bool useLocalAgreement = true;

    // Parole già mostrate: non vengono più modificate.
    private readonly List<string> stableWords = new List<string>();

    // Parole dell'aggiornamento precedente, per il confronto.
    private string[] previousWords = new string[0];

    private string fullText = string.Empty;
    private string displayedPageText = string.Empty;

    private int currentPage = 1;
    private int pageCount = 1;
    private float nextPageTime;

    private void Awake()
    {
        if (subtitleText == null)
        {
            Debug.LogError("SubtitleText non assegnato.");
            enabled = false;
            return;
        }

        subtitleText.richText = false;
        subtitleText.raycastTarget = false;
        subtitleText.enableAutoSizing = false;
        subtitleText.overflowMode = TextOverflowModes.Page;

        ClearSubtitle();
    }

    public void ShowSubtitle(string subtitle)
    {
        if (subtitleText == null)
        {
            return;
        }

        string incoming = subtitle ?? string.Empty;

        if (incoming == fullText)
        {
            return;
        }

        fullText = incoming;
        subtitleText.SetText(fullText);

        RefreshPage();
    }

    // Aggiornamento della trascrizione dal server.
    public void ShowTranscriptionUpdate(string transcript, bool isFinal)
    {
        string text = transcript ?? string.Empty;

        if (!useLocalAgreement)
        {
            ShowSubtitle(text);
            return;
        }

        string[] words = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

        if (isFinal)
        {
            // A fine sessione il testo è definitivo: lo mostriamo così com'è.
            stableWords.Clear();
            stableWords.AddRange(words);
            previousWords = new string[0];
            ShowSubtitle(string.Join(" ", stableWords));
            return;
        }

        // 1) Prefisso comune tra questo aggiornamento e il precedente:
        //    sono le parole su cui Whisper "concorda".
        int agreed = 0;
        int limit = Math.Min(words.Length, previousWords.Length);
        while (agreed < limit && Normalize(words[agreed]) == Normalize(previousWords[agreed]))
        {
            agreed++;
        }

        previousWords = words;

        if (agreed == 0)
        {
            return;
        }

        // 2) Il server invia solo la finestra di audio recente, non tutta la sessione:
        //    le parole concordate possono ripetere la parte finale del testo già mostrato.
        //    Cerchiamo la sovrapposizione più lunga tra la fine del testo mostrato
        //    e l'inizio delle parole concordate, e aggiungiamo solo il resto.
        int overlap = LongestOverlap(stableWords, words, agreed);

        if (overlap >= agreed)
        {
            return;
        }

        for (int i = overlap; i < agreed; i++)
        {
            stableWords.Add(words[i]);
        }

        ShowSubtitle(string.Join(" ", stableWords));
    }

    // Lunghezza massima k tale che le ultime k parole mostrate coincidono
    // con le prime k parole concordate.
    private static int LongestOverlap(List<string> shown, string[] words, int agreed)
    {
        int max = Math.Min(shown.Count, agreed);

        for (int k = max; k > 0; k--)
        {
            int offset = shown.Count - k;
            int matches = 0;

            for (int j = 0; j < k; j++)
            {
                if (Normalize(shown[offset + j]) == Normalize(words[j]))
                {
                    matches++;
                }
            }

            // Sovrapposizioni brevi: devono coincidere tutte le parole.
            // Più lunghe: tolleriamo qualche parola ricalcolata da Whisper
            // (es. "questo" -> "questa"), per non ripetere frasi già mostrate.
            bool accepted = k <= 2 ? matches == k : matches >= Math.Ceiling(0.6 * k);

            if (accepted)
            {
                return k;
            }
        }

        return 0;
    }

    // Confronto tollerante: ignora maiuscole e punteggiatura.
    private static string Normalize(string word)
    {
        StringBuilder sb = new StringBuilder(word.Length);
        foreach (char c in word)
        {
            if (char.IsLetterOrDigit(c))
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }
        return sb.ToString();
    }

    private void RefreshPage()
    {
        subtitleText.ForceMeshUpdate();

        pageCount = Mathf.Max(
            1,
            subtitleText.textInfo.pageCount
        );

        currentPage = Mathf.Clamp(currentPage, 1, pageCount);
        subtitleText.pageToDisplay = currentPage;

        string pageText = GetCurrentPageText();

        // Un aggiornamento identico non prolunga il timer.
        // Se la pagina cambia, concediamo tempo per leggerla.
        if (pageText != displayedPageText)
        {
            displayedPageText = pageText;

            int words = pageText.Split(
                (char[])null,
                StringSplitOptions.RemoveEmptyEntries
            ).Length;

            float readingTime = Mathf.Max(
                minimumReadingSeconds,
                2f + words * secondsPerWord
            );

            nextPageTime = Time.unscaledTime + readingTime;
        }
    }

    private string GetCurrentPageText()
    {
        TMP_TextInfo info = subtitleText.textInfo;

        if (info.characterCount == 0)
        {
            return string.Empty;
        }

        TMP_PageInfo page = info.pageInfo[currentPage - 1];

        int firstCharacter = Mathf.Clamp(
            page.firstCharacterIndex,
            0,
            info.characterCount - 1
        );

        int lastCharacter = Mathf.Clamp(
            page.lastCharacterIndex,
            firstCharacter,
            info.characterCount - 1
        );

        int start = info.characterInfo[firstCharacter].index;
        int end = info.characterInfo[lastCharacter].index + 1;

        end = Mathf.Min(end, fullText.Length);

        return fullText.Substring(start, end - start);
    }

    private void Update()
    {
        // L'ultima pagina resta visibile durante le pause.
        if (currentPage >= pageCount)
        {
            return;
        }

        if (Time.unscaledTime < nextPageTime)
        {
            return;
        }

        currentPage++;
        displayedPageText = string.Empty;

        RefreshPage();
    }

    public void ClearSubtitle()
    {
        stableWords.Clear();
        previousWords = new string[0];

        fullText = string.Empty;
        displayedPageText = string.Empty;
        currentPage = 1;
        pageCount = 1;
        nextPageTime = 0f;

        if (subtitleText != null)
        {
            subtitleText.SetText(string.Empty);
            subtitleText.pageToDisplay = 1;
        }
    }
}