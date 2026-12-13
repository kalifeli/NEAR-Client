using System;
using System.Collections.Concurrent;
using UnityEngine.XR.MagicLeap;

public sealed class RecordService : IDisposable
{
    private const int BufferLenghtSeconds = 10;

    private readonly MLAudioInput.MicCaptureType captureType = MLAudioInput.MicCaptureType.WorldCapture;
    
    private MLAudioInput.BufferClip audioBuffer;

    // Coda FIFO che mantiene i blocchi audio in attesa di elaborazione.
    private ConcurrentQueue<float[]> pendingSamples = new ConcurrentQueue<float[]>();

    // Evento che mantiene la funzione di callback da eseguire a seguito dell'aggiunta di un nuovo blocco audio
    private Action<float[]> samplesCallback;


    public event Action<float[], int> SamplesAvailable;

#if UNITY_EDITOR
    // Nell'Editor l'audio arriva da un file (EditorAudioFileSource)
    // oppure dal microfono del Mac (EditorMicrophoneSource).
    private IEditorAudioSource editorMicrophone;
#endif

    public bool IsRecording
    {
        get
        {
#if UNITY_EDITOR
            return editorMicrophone != null && editorMicrophone.IsRecording;
#else
            return audioBuffer != null;
#endif
        }
    }

    public int SampleRate { get; private set; }

    public int Channels { get; private set; }


    public void StartRecording()
    {
        if (IsRecording)
        {
            return;
        }

#if UNITY_EDITOR
        EditorAudioFileInput fileInput = EditorAudioFileInput.Active;

        if (fileInput != null && fileInput.UseFile)
        {
            editorMicrophone = new EditorAudioFileSource(fileInput.TestClip);
        }
        else
        {
            editorMicrophone = new EditorMicrophoneSource();
        }

        editorMicrophone.Start();
        SampleRate = editorMicrophone.SampleRate;
        Channels = editorMicrophone.Channels;
        return;
#else
        SampleRate = MLAudioInput.GetSampleRate(captureType);
        Channels = MLAudioInput.GetChannels(captureType);

        var sessionQueue = new ConcurrentQueue<float[]>();
        pendingSamples = sessionQueue;

        samplesCallback = samples =>
        {
            float[] copy = (float[])samples.Clone();
            sessionQueue.Enqueue(copy);
        };

        audioBuffer = new MLAudioInput.BufferClip(
            captureType,
            BufferLenghtSeconds,
            SampleRate
        );

        audioBuffer.OnReceivedSamples += samplesCallback;
#endif
    }

    public int ReadAvailableSamples()
    {
#if UNITY_EDITOR
        float[] editorSamples = editorMicrophone?.ReadNewSamplesAsStereo();

        if (editorSamples == null || editorSamples.Length == 0)
        {
            return 0;
        }

        SamplesAvailable?.Invoke(editorSamples, editorSamples.Length);
        return editorSamples.Length;
#else
       int totalSamplesRead = 0;

       while(pendingSamples.TryDequeue(out float[] samples))
        {
            totalSamplesRead += samples.Length;

            SamplesAvailable?.Invoke(samples, samples.Length);
        }

        return totalSamplesRead;
#endif
    }

    public void StopRecording()
    {
        if (!IsRecording)
        {
            return;
        }

#if UNITY_EDITOR
        // Inviamo gli ultimi campioni prima di chiudere il microfono.
        ReadAvailableSamples();
        editorMicrophone.Stop();
        editorMicrophone = null;
        return;
#else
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
#endif
    }

    public void Dispose()
    {
        StopRecording();
    }
}
