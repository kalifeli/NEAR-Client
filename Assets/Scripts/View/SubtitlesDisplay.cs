using System;
using TMPro;
using UnityEngine;

/// <summary>
/// Shows the transcription in the caption panel (TextMeshPro), split into
/// pages when it does not fit.
/// </summary>
/// <remarks>
/// Each update replaces the whole text. When the text needs more than one
/// page, each page stays on screen for
/// <c>max(minimumReadingSeconds, 2 s + secondsPerWord × words)</c>,
/// then the next one is shown. The last page stays visible during pauses.
/// Panel size, font and position are set in the scene.
/// </remarks>
public class SubtitlesDisplay : MonoBehaviour
{
    [SerializeField, Tooltip("TextMeshPro text of the caption panel")]
    private TMP_Text subtitleText;

    [SerializeField, Min(1f), Tooltip("Minimum time each page stays on screen, in seconds")]
    private float minimumReadingSeconds = 6f;

    [SerializeField, Min(0.1f), Tooltip("Extra reading time per word on the page, in seconds")]
    private float secondsPerWord = 0.55f;

    // Whole text received from the server.
    private string fullText = string.Empty;

    // Text of the page currently shown, used to restart the timer only when the page changes.
    private string displayedPageText = string.Empty;

    private int currentPage = 1;
    private int pageCount = 1;

    // Time (unscaled) after which the next page can be shown.
    private float nextPageTime;

    private void Awake()
    {
        if (subtitleText == null)
        {
            Debug.LogError("SubtitleText non assegnato.");
            enabled = false;
            return;
        }

        // Plain text only; pages instead of shrinking or cutting the text.
        subtitleText.richText = false;
        subtitleText.raycastTarget = false;
        subtitleText.enableAutoSizing = false;
        subtitleText.overflowMode = TextOverflowModes.Page;

        ClearSubtitle();
    }

    /// <summary>
    /// Replaces the text of the panel. An identical text is ignored,
    /// so the current page and its timer are not reset.
    /// </summary>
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

    // Recomputes the pages and starts the reading timer when the shown page changes.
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

        // An identical page does not extend the timer;
        // a new page gets time to be read.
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

    // Returns the text of the page currently shown.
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
        // The last page stays visible during pauses.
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

    /// <summary>Empties the panel and resets the pages, for example at the start of a session.</summary>
    public void ClearSubtitle()
    {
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