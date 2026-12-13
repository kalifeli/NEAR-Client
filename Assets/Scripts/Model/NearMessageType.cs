/// <summary>
/// Values of the <c>type</c> field of the NEAR application protocol.
/// </summary>
public static class NearMessageType
{
    /// <summary>Client → server: checks that the server responds.</summary>
    public const string Ping = "ping";

    /// <summary>Server → client: reply to a ping, with the same content.</summary>
    public const string Pong = "pong";

    /// <summary>Client → server: opens an audio session; the content declares the audio format.</summary>
    public const string AudioStart = "audio_start";

    /// <summary>Client → server: no more audio will be sent for the session.</summary>
    public const string AudioEnd = "audio_end";

    /// <summary>Server → client: current text of the session (confirmed + provisional).</summary>
    public const string Transcription = "transcription";

    /// <summary>Server → client: final text of the session.</summary>
    public const string TranscriptionFinal = "transcription_final";

    /// <summary>Server → client: confirms <c>audio_start</c> or <c>audio_end</c>.</summary>
    public const string Ack = "ack";

    /// <summary>Server → client: a command was rejected or the session failed.</summary>
    public const string Error = "error";
}
