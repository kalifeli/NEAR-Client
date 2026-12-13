using System;

/// <summary>
/// Text message of the NEAR application protocol:
/// <c>{"type": "...", "content": "..."}</c>.
/// </summary>
/// <remarks>
/// Serialized with <see cref="UnityEngine.JsonUtility"/>, so the field names
/// must match the JSON keys. The protocol is documented in
/// <c>PROTOCOL_EN.md</c> in the NEAR-Server repository.
/// </remarks>
[Serializable]
public class NearMessage
{
    /// <summary>Message type, one of the values in <see cref="NearMessageType"/>.</summary>
    public string type;

    /// <summary>Message content; its meaning depends on <see cref="type"/>.</summary>
    public string content;

    /// <summary>Empty constructor required by <see cref="UnityEngine.JsonUtility"/>.</summary>
    public NearMessage() {}

    /// <summary>Creates a message; a <c>null</c> content becomes an empty string.</summary>
    public NearMessage(string type, string content)
    {
        this.type = type;
        this.content = content ?? "";
    }
}
