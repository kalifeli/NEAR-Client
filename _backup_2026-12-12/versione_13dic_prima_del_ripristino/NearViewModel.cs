using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public class NearViewModel: IDisposable
{
    private readonly WebSocketService service;
    private CancellationTokenSource cancellation;
    private Task ricezione;
    public string CurrentSubtitle { get; private set; } = "In attesa di una conversazione ...";
    public event Action<string> SubtitleChanged;

    // Aggiornamenti della trascrizione (testo, è finale?), separati dai messaggi di stato.
    public event Action<string, bool> TranscriptionUpdated;

    public NearViewModel(WebSocketService service)
    {
        this.service = service;
        this.service.MessageReceived += OnMessageReceived;
    }

    public async Task<bool> ConnectAsync(string ipAddress, int port, TimeSpan timeout)
    {
        cancellation?.Dispose();
        cancellation = new CancellationTokenSource();

        SetSubtitle($"Connessione a {ipAddress}:{port}...");

        // Token che scade dopo "timeout" oppure quando il ViewModel viene chiuso.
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
            SetSubtitle($"Server {ipAddress}:{port} non risponde");
            return false;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[ViewModel] Connessione a {ipAddress}:{port} fallita: {e.Message}");
            SetSubtitle($"Connessione a {ipAddress}:{port} fallita");
            return false;
        }

        SetSubtitle("Connesso. In attesa di una conversazione");

        ricezione = ReceiveAsync(); // chiamato senza await perchè è un'operazione che dura per tutta la durante della connessione

        return true;
    }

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
        }catch(Exception e)
        {
            Debug.LogError("[WebSocket] Errore nella trasmissione del messaggio di Ping:" + e.Message);
        }
        
    }

    public async Task ReceiveAsync()
    {
        try
        {
            await service.ReceiveMessageAsync(cancellation.Token);
            SetSubtitle("Connessione chiusa dal server");
            
        }catch(Exception e)
        {
            Debug.LogError("[ViewModel] Errore in ricezione: " + e.Message);
            SetSubtitle("Connessione persa.");
        }
    }

    private async void OnMessageReceived(NearMessage messaggio)
    {
        if(messaggio == null)
        {
            Debug.LogWarning("[ViewModel] Rx: messaggio non valido");
            return;
        }else if(
            messaggio.type == NearMessageType.Transcription ||
            messaggio.type == NearMessageType.TranscriptionFinal
        )
        {
            Debug.Log($"[Trascrizione ricevuta] {messaggio.type}: {messaggio.content}");

            CurrentSubtitle = messaggio.content ?? string.Empty;
            TranscriptionUpdated?.Invoke(
                CurrentSubtitle,
                messaggio.type == NearMessageType.TranscriptionFinal
            );
            
        }else if(messaggio.type == NearMessageType.Ping)
        {
            Debug.Log("[ViewModel] Pong ricevuto: il server risponde");

            // Prepariamo un messaggio PONG
            NearMessage pong = new NearMessage(NearMessageType.Pong, messaggio.content);

            // Inviamo il messaggio
            await service.SendMessageAsync(pong, cancellation.Token);

        }else if(messaggio.type == NearMessageType.Pong){
            SetSubtitle(messaggio.content);
            Debug.Log("[WebSocket] Rx: Messaggio di PONG arrivato correttamente");
        }
        else if(messaggio.type == NearMessageType.Error)
        {
            Debug.LogWarning("[ViewModel] Errore dal server");
        }
        else
        {
            Debug.Log("[ViewModel] Tipo non gestito " + messaggio.content);
        }
    }
    public void SetSubtitle(string subtitle)
    {
        string newSubtitle = subtitle ?? string.Empty;

        if(newSubtitle == CurrentSubtitle)
        {
            return;
        }

        CurrentSubtitle = newSubtitle;

        SubtitleChanged?.Invoke(CurrentSubtitle);
    }

    public void Dispose()
    {
        service.MessageReceived -= OnMessageReceived; // disicrizione dall'evento MessageReceived
        cancellation?.Cancel(); // ferma il lavoro di tutte le operazioni che hanno ricevuto il token
        cancellation?.Dispose(); // libera le risorse che usa internamente
        
    }
}
