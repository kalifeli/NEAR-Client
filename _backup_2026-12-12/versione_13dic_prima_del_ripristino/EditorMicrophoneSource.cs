#if UNITY_EDITOR
using System;
using UnityEngine;

// Solo nell'Editor: acquisisce l'audio dal microfono del Mac e lo restituisce
// nello stesso formato di Magic Leap 2 in World Capture, cioè campioni float
// stereo interleaved (L, R, L, R, ...) a 48 kHz. In questo modo il resto della
// catena (NearAudioConverter, WebSocket, server) resta identico.
// Questa classe non viene compilata nella build per il visore.
public sealed class EditorMicrophoneSource : IEditorAudioSource, System.IDisposable
{
    public const int TargetSampleRate = 48000;

    // Lunghezza del buffer circolare in cui Unity scrive l'audio del microfono.
    private const int ClipLengthSeconds = 10;

    private string deviceName;
    private AudioClip clip;
    private int lastPosition;

    // Diagnostica: livello medio del segnale, stampato circa una volta al secondo.
    private double levelSumSquares;
    private int levelCount;

    public bool IsRecording => clip != null;

    public int SampleRate { get; private set; }

    // Come World Capture: due canali.
    public int Channels => 2;

    public void Start()
    {
        if (IsRecording)
        {
            return;
        }

        if (Microphone.devices.Length == 0)
        {
            throw new InvalidOperationException("Nessun microfono disponibile sul Mac.");
        }

        deviceName = ChooseDevice(Microphone.devices);

        // loop = true: il clip è un buffer circolare che Unity riempie di continuo.
        clip = Microphone.Start(deviceName, true, ClipLengthSeconds, TargetSampleRate);

        if (clip == null)
        {
            throw new InvalidOperationException("Impossibile avviare il microfono: " + deviceName);
        }

        SampleRate = clip.frequency;
        lastPosition = 0;
        levelSumSquares = 0;
        levelCount = 0;

        Debug.Log($"[EditorMic] Microfono '{deviceName}': {clip.frequency} Hz, {clip.channels} canale/i.");
    }

    // Sceglie il microfono fisico del Mac, evitando i dispositivi virtuali
    // (Teams, Zoom, ecc.), che spesso restituiscono solo silenzio.
    private static string ChooseDevice(string[] devices)
    {
        Debug.Log("[EditorMic] Dispositivi disponibili: " + string.Join(" | ", devices));

        string[] virtualHints = { "teams", "zoom", "blackhole", "virtual", "aggregate", "soundflower", "loopback" };

        foreach (string device in devices)
        {
            string name = device.ToLowerInvariant();
            if (name.Contains("macbook") || name.Contains("microfono") || name.Contains("microphone"))
            {
                bool isVirtual = false;
                foreach (string hint in virtualHints)
                {
                    if (name.Contains(hint)) { isVirtual = true; break; }
                }
                if (!isVirtual) return device;
            }
        }

        foreach (string device in devices)
        {
            string name = device.ToLowerInvariant();
            bool isVirtual = false;
            foreach (string hint in virtualHints)
            {
                if (name.Contains(hint)) { isVirtual = true; break; }
            }
            if (!isVirtual) return device;
        }

        return devices[0];
    }

    // Restituisce i campioni arrivati dall'ultima lettura, in stereo interleaved.
    // Restituisce null se non ci sono campioni nuovi.
    public float[] ReadNewSamplesAsStereo()
    {
        if (!IsRecording)
        {
            return null;
        }

        int position = Microphone.GetPosition(deviceName);

        if (position < 0 || position == lastPosition)
        {
            return null;
        }

        // Numero di frame nuovi, tenendo conto che il buffer è circolare.
        int frames = position > lastPosition
            ? position - lastPosition
            : clip.samples - lastPosition + position;

        int channels = clip.channels;
        float[] raw = new float[frames * channels];

        // GetData legge a partire da lastPosition; se arriva alla fine del clip
        // riprende dall'inizio (buffer circolare).
        clip.GetData(raw, lastPosition);
        lastPosition = position;

        // Il microfono del Mac è di solito mono: duplichiamo il canale su L e R.
        // NearAudioConverter farà (L + R) / 2 e otterrà di nuovo lo stesso valore.
        float[] stereo = new float[frames * 2];

        for (int f = 0; f < frames; f++)
        {
            float mono = 0f;

            for (int c = 0; c < channels; c++)
            {
                mono += raw[f * channels + c];
            }

            mono /= channels;

            stereo[2 * f] = mono;
            stereo[2 * f + 1] = mono;

            levelSumSquares += mono * mono;
            levelCount++;
        }

        if (levelCount >= SampleRate)
        {
            double rms = Math.Sqrt(levelSumSquares / levelCount);
            // Silenzio assoluto (0) di solito significa permesso microfono negato.
            Debug.Log($"[EditorMic] Livello RMS ultimo secondo: {rms:0.0000}");
            levelSumSquares = 0;
            levelCount = 0;
        }

        return stereo;
    }

    public void Stop()
    {
        if (!IsRecording)
        {
            return;
        }

        Microphone.End(deviceName);
        clip = null;
    }

    public void Dispose()
    {
        Stop();
    }
}
#endif
