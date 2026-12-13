using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Holds the text shown in the caption panel and the connection state.
/// </summary>
/// <remarks>
/// Connects <see cref="WebSocketService"/> to the view: transcription
/// messages and connection states become the current subtitle, and every
/// change is raised through <see cref="SubtitleChanged"/>.
/// Session control (start/stop button, microphone) is handled by
/// <see cref="WebSocketClient"/>.
/// </remarks>
public class NearViewModel : IDisposable
{
    private readonly WebSocketService service;

    // Cancels the receive loop and pending operations when the view model is disposed.
    private CancellationTokenSource cancellation;

    // Receive loop, running for the whole connection.
    private Task ricezione;

    /// <summary>Text currently shown in the caption panel.</summary>
    public string CurrentSubtitle { get; private set; } = "Waiting for a conversation...";

    /// <summary>Raised when <see cref="CurrentSubtitle"/> changes.</summary>
    public event Action<string> SubtitleChanged;

    public NearViewModel(WebSocketService service)
    {
        this.service = service;
        this.service.MessageReceived += OnMessageReceived;
    }

    /// <summary>
    /// Connects to the server and starts the receive loop.
    /// The caption panel reports the progress and the outcome.
    /// </summary>
    /// <returns><c>true</c> if the connection succeeded within <paramref name="timeout"/>.</returns>
    public async Task<bool> ConnectAsync(string ipAddress, int port, TimeSpan timeout)
    {
        cancellation?.Dispose();
        cancellation = new CancellationTokenSource();

        SetSubtitle($"Connecting to {ipAddress}:{port}...");

        // Token cancelled after "timeout" or when the view model is disposed.
        using CancellationTokenSource timeoutCts =
            CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
        timeoutCts.CancelAfter(timeout);

        try
        {
            await service.ConnectAsync(ipAddress, port, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            Debug.LogWarning($"[ViewModel] Timeout: {ipAddress}:{port} non risponde entro {timeout.TotalSeconds} s");
            SetSubtitle($"Server {ipAddress}:{port} is not responding");
            return false;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[ViewModel] Connessione a {ipAddress}:{port} fallita: {e.Message}");
            SetSubtitle($"Connection to {ipAddress}:{port} failed");
            return false;
        }

        SetSubtitle("Connected. Waiting for a conversation");

        // Not awaited: the receive loop lasts for the whole connection.
        ricezione = ReceiveAsync();

        return true;
    }

    /// <summary>
    /// Sends a <c>ping</c> to the server. Diagnostic helper, used to check
    /// the connection during development; the reply is shown in the panel.
    /// </summary>
    public async Task SendPingAsync()
    {
        try
        {
            await service.SendMessageAsync(
                new NearMessage(
                    NearMessageType.Ping,
                    "ciao"
                ),
                cancellation.Token
            );

            Debug.Log("[WebSocket] Tx: messaggio di Ping inviato correttamente");
        }
        catch (Exception e)
        {
            Debug.LogError("[WebSocket] Errore nella trasmissione del messaggio di Ping:" + e.Message);
        }
    }

    /// <summary>
    /// Receives messages until the connection ends, then reports in the
    /// panel whether it was closed by the server or lost.
    /// The client does not reconnect automatically.
    /// </summary>
    public async Task ReceiveAsync()
    {
        try
        {
            await service.ReceiveMessageAsync(cancellation.Token);
            SetSubtitle("Connection closed by the server");
        }
        catch (Exception e)
        {
            Debug.LogError("[ViewModel] Errore in ricezione: " + e.Message);
            SetSubtitle("Connection lost.");
        }
    }

    // Updates the subtitle from the received messages.
    // ack and error are only logged here; the session flow
    // (start/stop button) is handled by WebSocketClient.
    private async void OnMessageReceived(NearMessage messaggio)
    {
        if (messaggio == null)
        {
            Debug.LogWarning("[ViewModel] Rx: messaggio non valido");
            return;
        }
        else if (
            messaggio.type == NearMessageType.Transcription ||
            messaggio.type == NearMessageType.TranscriptionFinal
        )
        {
            // Each update contains the whole current text: replace, do not append.
            Debug.Log($"[Trascrizione ricevuta] {messaggio.type}: {messaggio.content}");
            SetSubtitle(messaggio.content);
        }
        else if (messaggio.type == NearMessageType.Ping)
        {
            Debug.Log("[ViewModel] Ping ricevuto: rispondo con un pong");

            NearMessage pong = new NearMessage(NearMessageType.Pong, messaggio.content);

            await service.SendMessageAsync(pong, cancellation.Token);
        }
        else if (messaggio.type == NearMessageType.Pong)
        {
            SetSubtitle(messaggio.content);
            Debug.Log("[WebSocket] Rx: Messaggio di PONG arrivato correttamente");
        }
        else if (messaggio.type == NearMessageType.Ack)
        {
            Debug.Log("[ViewModel] Ack ricevuto: " + messaggio.content);
        }
        else if (messaggio.type == NearMessageType.Error)
        {
            Debug.LogWarning("[ViewModel] Errore dal server: " + messaggio.content);
        }
        else
        {
            Debug.Log("[ViewModel] Tipo non gestito " + messaggio.type + ": " + messaggio.content);
        }
    }

    /// <summary>
    /// Sets the text of the caption panel. Raises <see cref="SubtitleChanged"/>
    /// only if the text changes.
    /// </summary>
    public void SetSubtitle(string subtitle)
    {
        string newSubtitle = subtitle ?? string.Empty;

        if (newSubtitle == CurrentSubtitle)
        {
            return;
        }

        CurrentSubtitle = newSubtitle;

        SubtitleChanged?.Invoke(CurrentSubtitle);
    }

    /// <summary>Unsubscribes from the service and cancels pending operations.</summary>
    public void Dispose()
    {
        service.MessageReceived -= OnMessageReceived;
        cancellation?.Cancel();
        cancellation?.Dispose();
    }
}
