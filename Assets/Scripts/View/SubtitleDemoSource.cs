using UnityEngine;
using System.Collections;

/// <summary>
/// Shows example sentences in the caption panel, without server or
/// microphone. Useful to check the panel layout in the Unity Editor.
/// </summary>
/// <remarks>
/// Disabled in the scene by default: enable the component to use it,
/// and disable it again before building for the headset.
/// </remarks>
public class SubtitleDemoSource : MonoBehaviour
{
    [SerializeField, Tooltip("Caption panel that receives the example sentences")]
    private SubtitlesDisplay subtitlesDisplay;

    [SerializeField, Min(0.5f), Tooltip("Seconds between two sentences")]
    private float intervalSeconds = 3f;

    [SerializeField, Tooltip("Start again from the first sentence after the last one")]
    private bool repeat = true;

    private readonly string[] demoMessages = new string[]
    {
        "Good morning, how are you?",

        "Welcome to the presentation of NEAR.",

        "This system turns speech into text you can read.",

        "Captions are received in real time.",

        "Speech is transcribed on the smartphone.",

        "The result is shown on Magic Leap 2."
    };

    void Start()
    {
        if (subtitlesDisplay == null)
        {
            Debug.Log("[SubtitleDemoSource] Subtitle Display non assegnato");
            enabled = false;
            return;
        }

        StartCoroutine(SimulateTranscription());
    }

    // Shows the sentences one after another, every intervalSeconds.
    private IEnumerator SimulateTranscription()
    {
        do
        {
            foreach (string message in demoMessages)
            {
                subtitlesDisplay.ShowSubtitle(message);
                Debug.Log(message);
                yield return new WaitForSeconds(intervalSeconds);
            }
        }
        while (repeat);
    }
}
