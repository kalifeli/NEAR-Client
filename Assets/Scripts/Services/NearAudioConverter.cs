using System;

/// <summary>
/// Converts interleaved stereo samples into mono 32-bit float PCM,
/// little-endian, the format expected by the NEAR server.
/// </summary>
/// <remarks>
/// Each mono sample is the average of a left/right pair:
/// <c>M = (L + R) / 2</c>. A pair split across two calls is completed
/// on the next call, so the converter keeps state between blocks.
/// Call <see cref="Reset"/> at the start of every recording.
/// </remarks>
public class NearAudioConverter
{
    // True when the left sample of a pair has been read and the right one is pending.
    private bool hasLeftSample = false;

    // Left sample waiting for its right sample.
    private float leftSample = 0f;

    /// <summary>
    /// Converts the first <paramref name="count"/> interleaved stereo samples
    /// into little-endian float32 mono bytes.
    /// </summary>
    /// <returns>The PCM bytes; may be empty if no complete pair was available.</returns>
    public byte[] Convert(float[] samples, int count)
    {
        byte[] pcm = new byte[samples.Length * 4];

        int bytesWritten = 0;

        for (int i = 0; i < count; i++)
        {
            // Wait for the first sample of the stereo pair.
            if (!hasLeftSample)
            {
                leftSample = samples[i];
                hasLeftSample = true;
                continue;
            }

            // Stereo -> mono: average of L_i and R_i.
            float mono = (leftSample + samples[i]) / 2f;
            hasLeftSample = false;
            byte[] sampleBytes = BitConverter.GetBytes(mono);

            if (!BitConverter.IsLittleEndian)
            {
                Array.Reverse(sampleBytes);
            }

            Buffer.BlockCopy(sampleBytes, 0, pcm, bytesWritten, 4);

            bytesWritten += 4;
        }

        Array.Resize(ref pcm, bytesWritten);

        return pcm;
    }

    /// <summary>Discards any incomplete stereo pair.</summary>
    public void Reset()
    {
        hasLeftSample = false;
        leftSample = 0f;
    }
}
