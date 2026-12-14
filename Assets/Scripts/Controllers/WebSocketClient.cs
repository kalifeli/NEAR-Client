using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Entry point of the NEAR headset client: connects to the server,
/// drives the start/stop button and streams the microphone audio.
/// </summary>
/// <remarks>
/// Session flow (see <c>PROTOCOL_EN.md</c> in the NEAR-Server repository):
/// <list type="number">
/// <item>the button sends <c>audio_start</c> and shows "Starting...";</item>
/// <item>on <c>ack: audio_start</c> the microphone starts
/// (<see cref="RecordController.StartAcquisition"/>);</item>
/// <item>each PCM block is sent in order as a binary message;</item>
/// <item>the button stops the microphone, waits for the last block and sends <c>audio_end</c>;</item>
/// <item>on <c>transcription_final</c> the button is enabled again.</item>
/// </list>
/// Server <c>error</c> messages are only logged by <see cref="NearViewModel"/>:
/// the button is not reset after an error.
/// </remarks>
public class WebSocketClient : MonoBehaviour
{
    [SerializeField, Tooltip("With the iPhone personal hotspot enabled, the phone is usually 172.20.10.1")]
    private string serverIpAddress = "172.20.10.1";

    [SerializeField]
    private int port = 8080;

    [SerializeField]
    private SubtitlesDisplay subtitlesDisplay;

    [SerializeField, Min(1f), Tooltip("Maximum waiting time for each connection attempt, in seconds")]
    private float connectTimeoutSeconds = 5f;

    [SerializeField, Min(1), Tooltip("Maximum number of connection attempts at startup")]
    private int maxConnectAttempts = 10;

    private NearViewModel viewModel;

    private WebSocketService service;

    [SerializeField]
    private RecordController recordController;

    [SerializeField]
    private Button startAcquisitionButton;

    [SerializeField]
    private TMP_Text startAcquisitionButtonText;

    private AcquisitionButtonState buttonState = AcquisitionButtonState.NotAvailable;

    // Last audio send; each new block is chained to it to keep the order.
    private Task lastAudioSend = Task.CompletedTask;

    // States of the start/stop button.
    private enum AcquisitionButtonState
    {
        Idle,
        Starting,
        Recording,
        Stopping,
        NotAvailable,
    }

    // Updates the state, label and availability of the button.
    private void SetButtonBehaviour(AcquisitionButtonState nuovoStato)
    {
        buttonState = nuovoStato;

        if (startAcquisitionButton == null || startAcquisitionButtonText == null)
        {
            Debug.Log("[WebSocketClient] ERRORE: riferimento al bottone e/o al testo mancanti");
            return;
        }

        if (nuovoStato == AcquisitionButtonState.Idle)
        {
            startAcquisitionButton.interactable = service.isConnected;
            startAcquisitionButtonText.text = "Start transcription";
        }
        else if (nuovoStato == AcquisitionButtonState.Starting)
        {
            startAcquisitionButton.interactable = false;
            startAcquisitionButtonText.text = "Starting...";
        }
        else if (nuovoStato == AcquisitionButtonState.Recording)
        {
            startAcquisitionButton.interactable = service.isConnected;
            startAcquisitionButtonText.text = "Stop transcription";
        }
        else if (nuovoStato == AcquisitionButtonState.Stopping)
        {
            startAcquisitionButton.interactable = false;
            startAcquisitionButtonText.text = "Stopping...";
        }
        else if (nuovoStato == AcquisitionButtonState.NotAvailable)
        {
            startAcquisitionButton.interactable = false;
        }
    }

    private void Awake()
    {
        if (subtitlesDisplay == null
        || startAcquisitionButton == null
        || startAcquisitionButtonText == null
        || recordController == null)
        {
            Debug.LogError("[EcoEyeWebSocketClient] Mancano i riferimenti nell'ispector");

            enabled = false;

            return;
        }

        service = new WebSocketService();

        viewModel = new NearViewModel(service);

        service.MessageReceived += onSessionMessageReceived;

        viewModel.SubtitleChanged += subtitlesDisplay.ShowSubtitle;

        recordController.RecordingStarted += OnRecordingStarted;

        SetButtonBehaviour(AcquisitionButtonState.NotAvailable);

        recordController.PcmConversionAvailable += OnPcmConversionAvailable;
    }

    // Connects to the server at startup, retrying up to maxConnectAttempts times.
    private async void Start()
    {
        Debug.Log("[EcoEye] WebSocketClient avviato.");

        try
        {
            await ConnectWithRetryAsync(destroyCancellationToken);
        }
        catch (OperationCanceledException)
        {
            // The object is being destroyed (for example when Play mode stops):
            // the UI may no longer exist, so it is not updated.
            Debug.Log("[EcoEye WS] Tentativi di connessione interrotti (oggetto distrutto).");
        }
        catch (Exception e)
        {
            Debug.LogError("[EcoEye WS] Errore durante la connessione: " + e);

            if (this != null)
            {
                SetButtonBehaviour(AcquisitionButtonState.NotAvailable);
            }
        }
    }

    // Tries to connect up to maxConnectAttempts times, waiting between attempts.
    private async Task ConnectWithRetryAsync(CancellationToken token)
    {
        TimeSpan timeout = TimeSpan.FromSeconds(connectTimeoutSeconds);

        for (int attempt = 1; attempt <= maxConnectAttempts; attempt++)
        {
            Debug.Log($"[EcoEye WS] Tentativo {attempt}/{maxConnectAttempts} verso ws://{serverIpAddress}:{port}/ws");

            bool connected = await viewModel.ConnectAsync(serverIpAddress, port, timeout);

            if (connected)
            {
                Debug.Log("[EcoEye WS] Connesso. isConnected = " + service.isConnected);
                SetButtonBehaviour(AcquisitionButtonState.Idle);
                return;
            }

            if (attempt < maxConnectAttempts)
            {
                float delaySeconds = GetRetryDelaySeconds(attempt);
                Debug.Log($"[EcoEye WS] Nuovo tentativo tra {delaySeconds:0.#} s");
                await Awaitable.WaitForSecondsAsync(delaySeconds, token);
            }
        }

        Debug.LogError($"[EcoEye WS] Server non raggiungibile dopo {maxConnectAttempts} tentativi.");
        viewModel.SetSubtitle($"Server {serverIpAddress}:{port} unreachable. Check the IP address and the server app on the phone.");
        SetButtonBehaviour(AcquisitionButtonState.NotAvailable);
    }

    // Pause between two connection attempts, in seconds (currently constant).
    private float GetRetryDelaySeconds(int attempt)
    {
        return 2f;
    }

    /// <summary>
    /// Clears the caption panel and sends <c>audio_start</c>.
    /// The microphone starts only when the server replies with the ack.
    /// </summary>
    public async Task StartStreaming()
    {
        subtitlesDisplay.ClearSubtitle();

        // New session: no audio send pending.
        lastAudioSend = Task.CompletedTask;

        NearMessage audio_start = new NearMessage(
            type: NearMessageType.AudioStart,
            content: "pcm_f32le;sample_rate=48000;channels=1"
        );

        await service.SendMessageAsync(
            audio_start,
            destroyCancellationToken
        );
    }

    // Advances the session on ack: audio_start and transcription_final.
    private void onSessionMessageReceived(NearMessage messaggio)
    {
        if (messaggio == null)
        {
            return;
        }

        if (
            messaggio.type == NearMessageType.Ack &&
            messaggio.content == "audio_start" &&
            buttonState == AcquisitionButtonState.Starting
        )
        {
            recordController.StartAcquisition();
        }
        else if (messaggio.type == NearMessageType.TranscriptionFinal && buttonState == AcquisitionButtonState.Stopping)
        {
            subtitlesDisplay.ClearSubtitle();
            SetButtonBehaviour(AcquisitionButtonState.Idle);
        }
    }

    // Stops the microphone, waits for the last audio block and sends audio_end.
    private async Task StopStreaming()
    {
        recordController.StopRecording();

        await lastAudioSend;

        NearMessage audio_end = new NearMessage(
            NearMessageType.AudioEnd,
            ""
        );

        await service.SendMessageAsync(
            audio_end,
            destroyCancellationToken
        );
    }

    private void OnRecordingStarted()
    {
        if (buttonState != AcquisitionButtonState.Starting)
        {
            return;
        }

        SetButtonBehaviour(AcquisitionButtonState.Recording);
    }

    /// <summary>
    /// Handler of the start/stop button (assigned in the scene, in the
    /// Button's OnClick list). Starts a session when idle and ends it
    /// while recording.
    /// </summary>
    public async void onButtonClick()
    {
        try
        {
            if (buttonState == AcquisitionButtonState.Recording)
            {
                SetButtonBehaviour(AcquisitionButtonState.Stopping);
                await StopStreaming();
                return;
            }

            if (service == null || !service.isConnected)
            {
                SetButtonBehaviour(AcquisitionButtonState.NotAvailable);
                return;
            }

            if (buttonState == AcquisitionButtonState.Idle)
            {
                SetButtonBehaviour(AcquisitionButtonState.Starting);
                await StartStreaming();
            }
        }
        catch (Exception error)
        {
            Debug.LogError(
                "[EcoEye] Operazione interrotta: " + error.Message
            );

            SetButtonBehaviour(AcquisitionButtonState.NotAvailable);
        }
    }

    // Queues a PCM block after the previous send, so blocks leave in order.
    private async void OnPcmConversionAvailable(byte[] pcmChunk)
    {
        lastAudioSend = SendAudioAfterAsync(
            lastAudioSend,
            pcmChunk,
            destroyCancellationToken
        );

        try
        {
            await lastAudioSend;
        }
        catch (OperationCanceledException)
        {
            // The operation was cancelled (object destroyed).
        }
        catch (Exception e)
        {
            Debug.LogError("[EcoEyeWebSocketClient] Errore nella trasmissione dell'audio PCM float32: " + e);
        }
    }

    // Waits for the previous send and then sends the new block.
    private async Task SendAudioAfterAsync(
        Task previousSend,
        byte[] pcmChunk,
        CancellationToken cancellationToken)
    {
        await previousSend;

        await service.SendAudioPcmAsync(
            pcmChunk,
            cancellationToken
        );
    }

    private void OnDestroy()
    {
        if (recordController != null)
        {
            recordController.PcmConversionAvailable -= OnPcmConversionAvailable;
            recordController.RecordingStarted -= OnRecordingStarted;
        }

        if (viewModel != null)
        {
            if (subtitlesDisplay != null)
            {
                viewModel.SubtitleChanged -= subtitlesDisplay.ShowSubtitle;
            }

            viewModel.Dispose();
        }

        if (service != null)
        {
            service.MessageReceived -= onSessionMessageReceived;
            service.Dispose();
        }
    }
}
