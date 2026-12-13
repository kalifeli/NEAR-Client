#if UNITY_EDITOR
using System;
using UnityEngine;

// Solo nell'Editor: legge un file audio (AudioClip) e lo restituisce
// a velocità reale (1 s di audio per ogni secondo trascorso), nello stesso
// formato di Magic Leap 2: stereo interleaved a 48 kHz.
// Non richiede il permesso del microfono ed è ripetibile.
public sealed class EditorAudioFileSource : IEditorAudioSource
{
    public const int TargetSampleRate = 48000;

    private readonly AudioClip clip;

    private float[] mono48k;      // tutto il file, mono, ricampionato a 48 kHz
    private int cursor;           // prossimo frame da inviare
    private float startTime;
    private bool finishedLogged;

    public EditorAudioFileSource(AudioClip clip)
    {
        this.clip = clip;
    }

    public bool IsRecording { get; private set; }

    public int SampleRate => TargetSampleRate;

    public int Channels => 2;

    public void Start()
    {
        if (IsRecording)
        {
            return;
        }

        if (clip == null)
        {
            throw new InvalidOperationException("Nessun file audio assegnato.");
        }

        // GetData funziona solo se il clip è decompresso in memoria
        // (Import Settings -> Load Type = Decompress On Load).
        float[] raw = new float[clip.samples * clip.channels];

        if (!clip.GetData(raw, 0))
        {
            throw new InvalidOperationException(
                "Impossibile leggere il file audio: imposta Load Type = Decompress On Load.");
        }

        // 1) Multicanale -> mono (media dei canali).
        float[] mono = new float[clip.samples];
        for (int f = 0; f < clip.samples; f++)
        {
            float sum = 0f;
            for (int c = 0; c < clip.channels; c++)
            {
                sum += raw[f * clip.channels + c];
            }
            mono[f] = sum / clip.channels;
        }

        // 2) Ricampionamento lineare a 48 kHz, se serve.
        mono48k = clip.frequency == TargetSampleRate
            ? mono
            : ResampleLinear(mono, clip.frequency, TargetSampleRate);

        cursor = 0;
        finishedLogged = false;
        startTime = Time.realtimeSinceStartup;
        IsRecording = true;

        Debug.Log($"[EditorFile] File '{clip.name}': {clip.length:0.0} s, " +
                  $"{clip.frequency} Hz, {clip.channels} canale/i -> inviato a 48000 Hz.");
    }

    public float[] ReadNewSamplesAsStereo()
    {
        if (!IsRecording)
        {
            return null;
        }

        // Quanti frame "sarebbero arrivati" dal microfono fino ad ora.
        int due = (int)((Time.realtimeSinceStartup - startTime) * TargetSampleRate);
        int end = Mathf.Min(due, mono48k.Length);

        if (end <= cursor)
        {
            if (cursor >= mono48k.Length && !finishedLogged)
            {
                finishedLogged = true;
                Debug.Log("[EditorFile] Fine del file: premi \"Termina trascrizione\".");
            }
            return null;
        }

        int frames = end - cursor;
        float[] stereo = new float[frames * 2];

        for (int f = 0; f < frames; f++)
        {
            float s = mono48k[cursor + f];
            stereo[2 * f] = s;
            stereo[2 * f + 1] = s;
        }

        cursor = end;
        return stereo;
    }

    public void Stop()
    {
        IsRecording = false;
    }

    private static float[] ResampleLinear(float[] input, int fromRate, int toRate)
    {
        int outLength = (int)((long)input.Length * toRate / fromRate);
        float[] output = new float[outLength];
        double step = (double)fromRate / toRate;

        for (int i = 0; i < outLength; i++)
        {
            double pos = i * step;
            int i0 = (int)pos;
            int i1 = Math.Min(i0 + 1, input.Length - 1);
            float t = (float)(pos - i0);
            output[i] = input[i0] * (1f - t) + input[i1] * t;
        }

        return output;
    }
}
#endif
