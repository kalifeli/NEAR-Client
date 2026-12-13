using System;
using UnityEngine;
using UnityEngine.Android;

/// <summary>
/// Controls microphone capture on Magic Leap 2 and converts the audio
/// into mono float32 PCM blocks ready to be sent to the server.
/// </summary>
/// <remarks>
/// Capture starts in <see cref="Update"/> after
/// <see cref="StartAcquisition"/> has been called and the microphone
/// permission is granted. Each block is raised through
/// <see cref="PcmConversionAvailable"/>.
/// Capture works only on the headset: in the Unity Editor
/// <see cref="StartAcquisition"/> does not start the microphone, so
/// <see cref="RecordingStarted"/> is never raised.
/// </remarks>
public class RecordController : MonoBehaviour
{
    private RecordService recordService;

    private NearAudioConverter pcmConverter;

    private PermissionCallbacks permissionCallbacks;

    // Set when capture has been requested and the permission is available;
    // read in Update, on the main thread, to start the microphone.
    private bool acquisitionRequested = false;

    /// <summary>Raised for each block of mono float32 little-endian PCM audio.</summary>
    public event Action<byte[]> PcmConversionAvailable;

    /// <summary>Raised when the microphone has actually started.</summary>
    public event Action RecordingStarted;

    void Awake()
    {
        recordService = new RecordService();
        pcmConverter = new NearAudioConverter();
        permissionCallbacks = new PermissionCallbacks();

        recordService.SamplesAvailable += OnSamplesAvailable;

        // Callbacks for when the user grants or denies the permission.
        permissionCallbacks.PermissionGranted += OnPermissionGranted;
        permissionCallbacks.PermissionDenied += OnPermissionDenied;
    }

    /// <summary>
    /// Starts the microphone and checks that the audio is 48 kHz stereo,
    /// the format expected by <see cref="NearAudioConverter"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The capture format is different.</exception>
    public void StartRecording()
    {
        if (recordService.IsRecording)
        {
            return;
        }

        pcmConverter.Reset();
        recordService.StartRecording();

        if (recordService.SampleRate != 48000 ||
            recordService.Channels != 2)
        {
            recordService.StopRecording();

            throw new InvalidOperationException(
                "Il convertitore richiede audio stereo a 48000 Hz."
            );
        }

        RecordingStarted?.Invoke();
    }

    /// <summary>
    /// Requests the start of capture. On the headset it checks or asks for
    /// the microphone permission; the microphone starts in the next
    /// <see cref="Update"/>.
    /// </summary>
    public void StartAcquisition()
    {
        Debug.Log("[RecordController] Richiesta di avvio acquisizione ricevuta.");

        // Capture already requested or running: ignore the request.
        if (acquisitionRequested || recordService.IsRecording)
        {
            Debug.Log("[Record] Acquisizione già richiesta o in corso: ignoro il click.");
            return;
        }

    #if UNITY_ANDROID && !UNITY_EDITOR

        if (Permission.HasUserAuthorizedPermission(Permission.Microphone))
        {
            acquisitionRequested = true;
        }
        else
        {
            Permission.RequestUserPermission(
                Permission.Microphone,
                permissionCallbacks
            );
        }
    #else
        // The Magic Leap 2 microphone is not available in the Editor.
        acquisitionRequested = false;
    #endif
    }

    /// <summary>
    /// Stops the microphone after delivering the blocks still queued.
    /// </summary>
    public void StopRecording()
    {
        acquisitionRequested = false;

        Debug.Log("[RecordController] Richiesta di termine acquisizione ricevuta.");

        try
        {
            recordService.ReadAvailableSamples();
        }
        finally
        {
            recordService.StopRecording();
        }
    }

    private void OnPermissionGranted(string permission)
    {
        if (permission == Permission.Microphone)
        {
            acquisitionRequested = true;
        }
    }

    private void OnPermissionDenied(string permission)
    {
        if (permission == Permission.Microphone)
        {
            acquisitionRequested = false;

            Debug.LogWarning("[Record] Permesso microfono negato.");
        }
    }

    // Converts each stereo block to mono PCM and forwards it.
    private void OnSamplesAvailable(float[] samples, int count)
    {
        byte[] audio_pcm = pcmConverter.Convert(samples, count);

        if (audio_pcm.Length > 0)
        {
            PcmConversionAvailable?.Invoke(audio_pcm);
        }
    }

    // Starts the microphone when requested and, while recording,
    // delivers the queued audio blocks on the main thread.
    void Update()
    {
        if (acquisitionRequested && !recordService.IsRecording)
        {
            try
            {
                acquisitionRequested = false;

                StartRecording();

                Debug.Log(
                    "[EcoEyeRecordController] Registrazione avviata."
                );
            }
            catch (Exception e)
            {
                Debug.LogError(
                    "[EcoEyeRecordController] Errore durante l'avvio: "
                    + e.Message
                );
            }
        }

        if (recordService.IsRecording)
        {
            recordService.ReadAvailableSamples();
        }
    }

    public void OnDestroy()
    {
        acquisitionRequested = false;

        recordService.SamplesAvailable -= OnSamplesAvailable;

        permissionCallbacks.PermissionGranted -= OnPermissionGranted;
        permissionCallbacks.PermissionDenied -= OnPermissionDenied;

        recordService.Dispose();
    }
}
