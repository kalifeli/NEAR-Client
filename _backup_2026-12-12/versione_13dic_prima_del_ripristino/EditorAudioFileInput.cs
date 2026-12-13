using UnityEngine;

// Componente di test: nell'Editor permette di usare un file audio al posto
// del microfono. Sul visore non ha alcun effetto (viene ignorato).
public class EditorAudioFileInput : MonoBehaviour
{
    [SerializeField, Tooltip("Solo Editor: se attivo, l'audio viene letto dal file invece che dal microfono del Mac")]
    private bool useFileInsteadOfMicrophone = true;

    [SerializeField, Tooltip("File audio da inviare al server (Load Type = Decompress On Load)")]
    private AudioClip testClip;

    public static EditorAudioFileInput Active { get; private set; }

    public bool UseFile => useFileInsteadOfMicrophone && testClip != null;

    public AudioClip TestClip => testClip;

    private void OnEnable()
    {
        Active = this;
    }

    private void OnDisable()
    {
        if (Active == this)
        {
            Active = null;
        }
    }
}
