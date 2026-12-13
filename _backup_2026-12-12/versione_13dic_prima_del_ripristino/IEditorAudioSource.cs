#if UNITY_EDITOR
// Solo nell'Editor: sorgente audio che sostituisce Magic Leap 2.
// Restituisce campioni float stereo interleaved (L, R, L, R, ...) come World Capture.
public interface IEditorAudioSource
{
    bool IsRecording { get; }
    int SampleRate { get; }
    int Channels { get; }
    void Start();
    float[] ReadNewSamplesAsStereo();
    void Stop();
}
#endif
