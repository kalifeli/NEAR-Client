using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Client desktop per provare il protocollo WebSocket NEAR senza Magic Leap.
/// Aggiungere il componente a un GameObject vuoto e premere Play.
/// </summary>
public sealed class NearUnityMicTestClient : MonoBehaviour
{
    private const int TargetSampleRate = 48000;
    private const int FramesPerMessage = 4800; // 100 ms a 48 kHz
    private const int MicrophoneBufferSeconds = 10;
    private const string AudioFormat = "pcm_f32le;sample_rate=48000;channels=1";

    [SerializeField] private string serverUrl = "ws://192.168.1.10:8080/ws";

    private readonly ConcurrentQueue<Action> _mainThreadActions = new ConcurrentQueue<Action>();
    private readonly object _sendLock = new object();
    private Task _sendTail = Task.CompletedTask;

    private ClientWebSocket _socket;
    private CancellationTokenSource _lifetime;
    private Task _receiveTask;
    private TaskCompletionSource<bool> _startAck;
    private TaskCompletionSource<string> _finalTranscript;

    private AudioClip _microphoneClip;
    private string _microphoneDevice = "";
    private int _lastMicrophonePosition;
    private bool _recording;
    private bool _connecting;
    private bool _stopping;
    private string _status = "Inserisci l'indirizzo del server e premi Connetti.";
    private string _transcript = "";
    private Vector2 _transcriptScroll;

    private bool IsConnected => _socket != null && _socket.State == WebSocketState.Open;

    private void Update()
    {
        while (_mainThreadActions.TryDequeue(out Action action))
            action();

        if (_recording)
            CaptureAvailableAudio(false);
    }

    private void OnGUI()
    {
        float margin = 20f;
        GUILayout.BeginArea(new Rect(margin, margin, Mathf.Max(400f, Screen.width - margin * 2f), Screen.height - margin * 2f));
        GUILayout.BeginVertical("box");
        GUILayout.Label("NEAR — client di prova microfono / WebSocket", BoldStyle(24));
        GUILayout.Space(10);

        GUILayout.BeginHorizontal();
        GUILayout.Label("Server", GUILayout.Width(70));
        GUI.enabled = !_connecting && !_recording && !IsConnected;
        serverUrl = GUILayout.TextField(serverUrl, GUILayout.MinWidth(250), GUILayout.Height(30));
        GUI.enabled = true;
        if (!IsConnected)
        {
            GUI.enabled = !_connecting;
            if (GUILayout.Button(_connecting ? "Connessione…" : "Connetti", GUILayout.Width(140), GUILayout.Height(30)))
                ConnectFromUi();
        }
        else
        {
            GUI.enabled = !_recording && !_stopping;
            if (GUILayout.Button("Disconnetti", GUILayout.Width(140), GUILayout.Height(30)))
                DisconnectFromUi();
        }
        GUI.enabled = true;
        GUILayout.EndHorizontal();

        GUILayout.Space(8);
        GUILayout.Label("Stato: " + _status, GUI.skin.box, GUILayout.MinHeight(32));
        GUILayout.BeginHorizontal();
        GUI.enabled = IsConnected && !_recording && !_stopping;
        if (GUILayout.Button("Avvia registrazione", GUILayout.Height(42)))
            StartRecordingFromUi();
        GUI.enabled = _recording && !_stopping;
        if (GUILayout.Button(_stopping ? "Attendo il risultato…" : "Termina e ricevi il finale", GUILayout.Height(42)))
            StopRecordingFromUi();
        GUI.enabled = true;
        GUILayout.EndHorizontal();

        GUILayout.Space(10);
        GUILayout.Label("Trascrizione ricevuta", BoldStyle(20));
        _transcriptScroll = GUILayout.BeginScrollView(_transcriptScroll, GUI.skin.box, GUILayout.ExpandHeight(true));
        GUILayout.Label(string.IsNullOrEmpty(_transcript) ? "Il testo ricevuto dal server apparirà qui." : _transcript,
            TranscriptStyle());
        GUILayout.EndScrollView();
        GUILayout.EndVertical();
        GUILayout.EndArea();
    }

    private async void ConnectFromUi()
    {
        _connecting = true;
        _status = "Connessione al server…";
        try
        {
            if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out Uri uri) ||
                (uri.Scheme != "ws" && uri.Scheme != "wss"))
                throw new FormatException("Inserisci un indirizzo ws:// valido, ad esempio ws://192.168.1.10:8080/ws.");

            _lifetime = new CancellationTokenSource();
            _socket = new ClientWebSocket();
            await _socket.ConnectAsync(uri, _lifetime.Token);
            _status = "Connesso. Puoi avviare la registrazione.";
            ClientWebSocket connectedSocket = _socket;
            CancellationToken token = _lifetime.Token;
            _receiveTask = Task.Run(() => ReceiveLoopAsync(connectedSocket, token));
        }
        catch (Exception exception)
        {
            _status = "Connessione non riuscita: " + exception.Message;
            await CloseSocketAsync();
        }
        finally
        {
            _connecting = false;
        }
    }

    private async void StartRecordingFromUi()
    {
        try { await StartRecordingAsync(); }
        catch (Exception exception)
        {
            _status = "Avvio non riuscito: " + exception.Message;
            StopLocalMicrophone();
        }
    }

    private async void StopRecordingFromUi()
    {
        try { await StopRecordingAsync(); }
        catch (Exception exception)
        {
            _status = "Errore durante la chiusura: " + exception.Message;
            _stopping = false;
        }
    }

    private async void DisconnectFromUi()
    {
        try
        {
            if (_recording) await StopRecordingAsync();
            await CloseSocketAsync();
        }
        catch (Exception exception)
        {
            _status = "Errore durante la disconnessione: " + exception.Message;
            await CloseSocketAsync();
        }
    }

    private async Task StartRecordingAsync()
    {
        if (!IsConnected) throw new InvalidOperationException("Prima connettiti al server.");
        if (_recording || _stopping) throw new InvalidOperationException("È già in corso una sessione.");
        if (Microphone.devices == null || Microphone.devices.Length == 0)
            throw new InvalidOperationException("Unity non rileva alcun microfono.");

        // Nome vuoto: usa il microfono predefinito del sistema operativo.
        _microphoneDevice = "";
        _microphoneClip = Microphone.Start(_microphoneDevice, true, MicrophoneBufferSeconds, TargetSampleRate);
        if (_microphoneClip == null)
            throw new InvalidOperationException("Unity non è riuscito ad avviare il microfono.");

        _status = "Attendo che il microfono inizi a registrare…";
        float deadline = Time.realtimeSinceStartup + 5f;
        while (!Microphone.IsRecording(_microphoneDevice) && Time.realtimeSinceStartup < deadline)
            await Task.Delay(50);

        if (!Microphone.IsRecording(_microphoneDevice))
            throw new InvalidOperationException("Il microfono non ha avviato la registrazione. Controlla i permessi di macOS.");
        if (_microphoneClip.frequency != TargetSampleRate)
            throw new InvalidOperationException("Il microfono produce " + _microphoneClip.frequency +
                " Hz; questo prototipo richiede 48000 Hz.");
        if (_microphoneClip.channels < 1)
            throw new InvalidOperationException("Unity ha restituito un numero di canali non valido.");

        _startAck = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _transcript = "";
        await QueueTextMessageAsync("audio_start", AudioFormat);
        Task ackOrTimeout = await Task.WhenAny(_startAck.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        if (ackOrTimeout != _startAck.Task)
            throw new TimeoutException("Il server non ha confermato audio_start entro 10 secondi.");
        await _startAck.Task;

        _lastMicrophonePosition = Microphone.GetPosition(_microphoneDevice);
        _recording = true;
        _status = "Registrazione attiva; parla vicino al microfono.";
    }

    private async Task StopRecordingAsync()
    {
        if (!_recording) return;
        _stopping = true;
        _status = "Invio dell'ultimo audio e attesa della trascrizione finale…";
        CaptureAvailableAudio(true);
        _recording = false;
        StopLocalMicrophone();

        Task pendingSends;
        lock (_sendLock) pendingSends = _sendTail;
        await pendingSends;

        _finalTranscript = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await QueueTextMessageAsync("audio_end", "");
        Task finalOrTimeout = await Task.WhenAny(_finalTranscript.Task, Task.Delay(TimeSpan.FromSeconds(45)));
        if (finalOrTimeout != _finalTranscript.Task)
            throw new TimeoutException("Il server non ha inviato transcription_final entro 45 secondi.");

        _transcript = await _finalTranscript.Task;
        _status = "Sessione conclusa. Puoi avviarne un'altra.";
        _stopping = false;
    }

    private void CaptureAvailableAudio(bool flushRemainder)
    {
        if (!_recording && !flushRemainder) return;
        if (_microphoneClip == null || !Microphone.IsRecording(_microphoneDevice)) return;

        int currentPosition = Microphone.GetPosition(_microphoneDevice);
        if (currentPosition < 0) return;
        int availableFrames = currentPosition - _lastMicrophonePosition;
        if (availableFrames < 0) availableFrames += _microphoneClip.samples;

        while (availableFrames >= FramesPerMessage || (flushRemainder && availableFrames > 0))
        {
            int framesToRead = Math.Min(FramesPerMessage, availableFrames);
            int channels = _microphoneClip.channels;
            float[] interleaved = new float[framesToRead * channels];
            if (!_microphoneClip.GetData(interleaved, _lastMicrophonePosition))
            {
                _status = "Unity non è riuscito a leggere i campioni dal microfono.";
                return;
            }

            float[] mono = new float[framesToRead];
            for (int frame = 0; frame < framesToRead; frame++)
            {
                float sum = 0f;
                for (int channel = 0; channel < channels; channel++)
                    sum += interleaved[frame * channels + channel];
                mono[frame] = sum / channels;
            }

            if (!BitConverter.IsLittleEndian)
            {
                _status = "Il test client richiede un computer little-endian.";
                return;
            }
            byte[] pcm = new byte[mono.Length * sizeof(float)];
            Buffer.BlockCopy(mono, 0, pcm, 0, pcm.Length);
            QueueBinaryMessage(pcm);

            _lastMicrophonePosition = (_lastMicrophonePosition + framesToRead) % _microphoneClip.samples;
            availableFrames -= framesToRead;
        }
    }

    private Task QueueTextMessageAsync(string type, string content)
    {
        string json = JsonUtility.ToJson(new NearMessage { type = type, content = content });
        return QueueSendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text);
    }

    private void QueueBinaryMessage(byte[] bytes) => _ = QueueSendAsync(bytes, WebSocketMessageType.Binary);

    private Task QueueSendAsync(byte[] bytes, WebSocketMessageType messageType)
    {
        lock (_sendLock)
        {
            Task previous = _sendTail;
            _sendTail = SendAfterAsync(previous, bytes, messageType);
            return _sendTail;
        }
    }

    private async Task SendAfterAsync(Task previous, byte[] bytes, WebSocketMessageType messageType)
    {
        try { await previous; }
        catch { /* Il successivo invio riporterà l'errore del socket. */ }

        ClientWebSocket socket = _socket;
        CancellationToken token = _lifetime != null ? _lifetime.Token : CancellationToken.None;
        if (socket == null || socket.State != WebSocketState.Open)
            throw new InvalidOperationException("WebSocket non connesso durante l'invio.");
        await socket.SendAsync(new ArraySegment<byte>(bytes), messageType, true, token);
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, CancellationToken token)
    {
        byte[] buffer = new byte[8192];
        try
        {
            while (!token.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                using (MemoryStream message = new MemoryStream())
                {
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            PostToMainThread(() => _status = "Il server ha chiuso la connessione.");
                            return;
                        }
                        message.Write(buffer, 0, result.Count);
                    }
                    while (!result.EndOfMessage);

                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        string json = Encoding.UTF8.GetString(message.ToArray());
                        NearMessage parsed = JsonUtility.FromJson<NearMessage>(json);
                        if (parsed != null)
                            PostToMainThread(() => HandleServerMessage(parsed));
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            PostToMainThread(() => _status = "Errore WebSocket: " + exception.Message);
        }
    }

    private void HandleServerMessage(NearMessage message)
    {
        switch (message.type)
        {
            case "ack":
                if (message.content == "audio_start") _startAck?.TrySetResult(true);
                if (message.content == "audio_end") _status = "Audio ricevuto; il server sta completando la trascrizione…";
                break;
            case "transcription":
                _transcript = message.content ?? "";
                break;
            case "transcription_final":
                _transcript = message.content ?? "";
                _finalTranscript?.TrySetResult(_transcript);
                break;
            case "error":
                _status = "Errore dal server: " + message.content;
                _startAck?.TrySetException(new InvalidOperationException(message.content));
                _finalTranscript?.TrySetException(new InvalidOperationException(message.content));
                break;
        }
    }

    private void PostToMainThread(Action action) => _mainThreadActions.Enqueue(action);

    private void StopLocalMicrophone()
    {
        if (_microphoneClip != null && Microphone.IsRecording(_microphoneDevice))
            Microphone.End(_microphoneDevice);
        _microphoneClip = null;
    }

    private async Task CloseSocketAsync()
    {
        _recording = false;
        StopLocalMicrophone();
        if (_lifetime != null)
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            _lifetime = null;
        }

        ClientWebSocket oldSocket = _socket;
        _socket = null;
        if (oldSocket != null)
        {
            try
            {
                if (oldSocket.State == WebSocketState.Open || oldSocket.State == WebSocketState.CloseReceived)
                    await oldSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Test client closed", CancellationToken.None);
            }
            catch { oldSocket.Abort(); }
            oldSocket.Dispose();
        }
        _status = "Disconnesso.";
    }

    private void OnDestroy()
    {
        _recording = false;
        StopLocalMicrophone();
        try { _lifetime?.Cancel(); } catch { }
        try { _socket?.Abort(); } catch { }
        try { _socket?.Dispose(); } catch { }
    }

    private static GUIStyle BoldStyle(int size)
    {
        GUIStyle style = new GUIStyle(GUI.skin.label) { fontSize = size, fontStyle = FontStyle.Bold };
        return style;
    }

    private static GUIStyle TranscriptStyle()
    {
        GUIStyle style = new GUIStyle(GUI.skin.label) { fontSize = 30, wordWrap = true, richText = false };
        return style;
    }

    [Serializable]
    public sealed class NearMessage
    {
        public string type;
        public string content;
    }
}
