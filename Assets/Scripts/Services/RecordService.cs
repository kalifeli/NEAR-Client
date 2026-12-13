using System;
using System.Collections.Concurrent;
using UnityEngine.XR.MagicLeap;

/// <summary>
/// Captures audio from the Magic Leap 2 microphones in
/// <see cref="MLAudioInput.MicCaptureType.WorldCapture"/> mode
/// (environment sound, 48 kHz stereo).
/// </summary>
/// <remarks>
/// The SDK delivers samples on its own thread. Each block is copied into a
/// thread-safe queue and handed to <see cref="SamplesAvailable"/> only when
/// <see cref="ReadAvailableSamples"/> is called from Unity's main thread.
/// Works only on the headset: <see cref="MLAudioInput"/> is not available
/// in the Unity Editor.
/// </remarks>
public sealed class RecordService : IDisposable
{
    // Length of the SDK audio buffer.
    private const int BufferLengthSeconds = 10;

    private readonly MLAudioInput.MicCaptureType captureType = MLAudioInput.MicCaptureType.WorldCapture;

    private MLAudioInput.BufferClip audioBuffer;

    // FIFO queue with the audio blocks waiting to be processed.
    private ConcurrentQueue<float[]> pendingSamples = new ConcurrentQueue<float[]>();

    // Callback registered on the SDK buffer for the current recording.
    private Action<float[]> samplesCallback;

    /// <summary>
    /// Raised on the main thread for each audio block:
    /// interleaved samples and their number.
    /// </summary>
    public event Action<float[], int> SamplesAvailable;

    /// <summary>True while the microphone is recording.</summary>
    public bool IsRecording
    {
        get
        {
            return audioBuffer != null;
        }
    }

    /// <summary>Sample rate reported by the SDK for the capture mode.</summary>
    public int SampleRate { get; private set; }

    /// <summary>Number of channels reported by the SDK for the capture mode.</summary>
    public int Channels { get; private set; }

    /// <summary>Starts recording; does nothing if already recording.</summary>
    public void StartRecording()
    {
        if (IsRecording)
        {
            return;
        }

        SampleRate = MLAudioInput.GetSampleRate(captureType);
        Channels = MLAudioInput.GetChannels(captureType);

        // A new queue for each recording, so late blocks of a previous
        // recording cannot mix with the new one.
        var sessionQueue = new ConcurrentQueue<float[]>();
        pendingSamples = sessionQueue;

        samplesCallback = samples =>
        {
            float[] copy = (float[])samples.Clone();
            sessionQueue.Enqueue(copy);
        };

        audioBuffer = new MLAudioInput.BufferClip(
            captureType,
            BufferLengthSeconds,
            SampleRate
        );

        audioBuffer.OnReceivedSamples += samplesCallback;
    }

    /// <summary>
    /// Raises <see cref="SamplesAvailable"/> for every queued block.
    /// Must be called from the main thread.
    /// </summary>
    /// <returns>The total number of samples delivered.</returns>
    public int ReadAvailableSamples()
    {
        int totalSamplesRead = 0;

        while (pendingSamples.TryDequeue(out float[] samples))
        {
            totalSamplesRead += samples.Length;

            SamplesAvailable?.Invoke(samples, samples.Length);
        }

        return totalSamplesRead;
    }

    /// <summary>
    /// Stops recording and delivers the blocks still in the queue.
    /// Does nothing if not recording.
    /// </summary>
    public void StopRecording()
    {
        if (!IsRecording)
        {
            return;
        }

        audioBuffer.OnReceivedSamples -= samplesCallback;

        try
        {
            audioBuffer.Dispose();
        }
        finally
        {
            audioBuffer = null;
            samplesCallback = null;
        }

        ReadAvailableSamples();
    }

    /// <summary>Stops recording, if active.</summary>
    public void Dispose()
    {
        StopRecording();
    }
}
