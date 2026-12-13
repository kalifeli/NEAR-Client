using UnityEngine;
using System;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// WebSocket connection to the NEAR server (<c>ws://&lt;ip&gt;:&lt;port&gt;/ws</c>).
/// </summary>
/// <remarks>
/// Sends JSON text messages (<see cref="NearMessage"/>) and binary audio
/// messages over the same socket. A single semaphore serializes all sends,
/// because <see cref="ClientWebSocket"/> does not allow concurrent sends.
/// Received text messages are raised through <see cref="MessageReceived"/>.
/// </remarks>
public class WebSocketService : IDisposable
{
    private ClientWebSocket socket;

    // Size of the receive buffer; longer messages arrive in several fragments.
    private const int BufferSize = 4096;

    // Only one send at a time on the socket.
    private readonly SemaphoreSlim semaphore = new SemaphoreSlim(1, 1);

    /// <summary>
    /// Raised for each text message received from the server.
    /// Invoked on the thread that completes the receive operation.
    /// </summary>
    public event Action<NearMessage> MessageReceived;

    /// <summary>True when the socket exists and is open.</summary>
    public bool isConnected
    {
        get
        {
            return socket != null && socket.State == WebSocketState.Open;
        }
    }

    /// <summary>
    /// Opens the connection to <c>ws://serverIpAddress:port/ws</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The service is already connected or connecting.</exception>
    public async Task ConnectAsync(
        string serverIpAddress,
        int port,
        CancellationToken cancellationToken)
    {
        if (socket != null)
        {
            throw new InvalidOperationException(
                "Servizio già inizializzato."
            );
        }

        string address = $"ws://{serverIpAddress}:{port}/ws";

        ClientWebSocket newSocket = new ClientWebSocket();
        socket = newSocket;

        try
        {
            await newSocket.ConnectAsync(
                new Uri(address),
                cancellationToken
            );
        }
        catch
        {
            // Release the failed socket so that a new attempt can start.
            newSocket.Dispose();
            if (socket == newSocket)
            {
                socket = null;
            }
            throw;
        }

        Debug.Log("[EcoEye WS] Handshake completato. Stato socket: " +
          newSocket.State);
    }

    /// <summary>Serializes <paramref name="messaggio"/> to JSON and sends it as a text message.</summary>
    /// <exception cref="InvalidOperationException">The socket is not connected.</exception>
    public async Task SendMessageAsync(
        NearMessage messaggio,
        CancellationToken cancellationToken
    )
    {
        if (messaggio == null)
        {
            throw new ArgumentNullException(nameof(messaggio));
        }

        string messaggio_json = JsonUtility.ToJson(messaggio);

        byte[] dati = Encoding.UTF8.GetBytes(messaggio_json);

        await semaphore.WaitAsync(cancellationToken);

        try
        {
            if (!isConnected)
            {
                throw new InvalidOperationException("WebSocket non connesso!");
            }

            await socket.SendAsync(
                new ArraySegment<byte>(dati),
                WebSocketMessageType.Text,
                true,
                cancellationToken
            );

            Debug.Log("[WebSocket] Tx: " + messaggio_json);
        }
        finally
        {
            semaphore.Release();
        }
    }

    /// <summary>Sends a block of float32 PCM audio as a binary message.</summary>
    /// <exception cref="InvalidOperationException">The socket is not connected.</exception>
    public async Task SendAudioPcmAsync(
        byte[] audio_pcm,
        CancellationToken cancellationToken
    )
    {
        await semaphore.WaitAsync(cancellationToken);

        try
        {
            if (!isConnected)
            {
                throw new InvalidOperationException("WebSocket non connesso!");
            }

            await socket.SendAsync(
                new ArraySegment<byte>(audio_pcm),
                WebSocketMessageType.Binary,
                true,
                cancellationToken
            );
        }
        finally
        {
            semaphore.Release();
        }
    }

    /// <summary>
    /// Receives messages until the server closes the connection, raising
    /// <see cref="MessageReceived"/> for each complete text message.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The socket is not connected, or the server sent a non-text message.
    /// </exception>
    public async Task ReceiveMessageAsync(
        CancellationToken cancellationToken
    )
    {
        if (!isConnected)
        {
            throw new InvalidOperationException("WebSocket non connesso");
        }

        byte[] buffer = new byte[BufferSize];

        while (socket.State == WebSocketState.Open)
        {
            using (var messageBytes = new MemoryStream())
            {
                WebSocketReceiveResult risultato;

                // A message may arrive in several fragments: collect them all.
                do
                {
                    risultato = await socket.ReceiveAsync(
                        new ArraySegment<byte>(buffer), // reuses the same buffer, no copy
                        cancellationToken
                    );

                    if (risultato.MessageType == WebSocketMessageType.Close)
                    {
                        return;
                    }

                    if (risultato.MessageType != WebSocketMessageType.Text)
                    {
                        throw new InvalidOperationException("Il server ha inviato un messaggio non testuale.");
                    }

                    messageBytes.Write(
                        buffer,
                        0,
                        risultato.Count
                    );

                } while (!risultato.EndOfMessage);

                string json_message = Encoding.UTF8.GetString(messageBytes.ToArray());

                NearMessage messaggio = JsonUtility.FromJson<NearMessage>(json_message);

                MessageReceived?.Invoke(messaggio);
            }
        }
    }

    /// <summary>Aborts and releases the socket.</summary>
    public void Dispose()
    {
        socket?.Abort();
        socket?.Dispose();
        socket = null;
    }
}
