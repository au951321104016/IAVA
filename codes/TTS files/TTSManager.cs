using System.Collections;
using UnityEngine;

namespace IAVA.TTS
{
    /// <summary>
    /// Unity-side TTS manager (Phase 2 deliverable).
    /// Owns the ITTSProvider, synthesises text, plays audio via AudioSource,
    /// and exposes phoneme timing for Phase 3 lip sync.
    ///
    /// Attach to any GameObject (e.g. CharacterRig).
    /// Assign an AudioSource component on the same or child object.
    /// </summary>
    public class TTSManager : MonoBehaviour
    {
        [Header("Audio")]
        [SerializeField] private AudioSource audioSource;

        [Header("Debug")]
        [SerializeField] private string testPhrase = "Hello, I am your virtual assistant.";
        [SerializeField] private bool speakOnStart = false;

        // The active TTS provider — swap this to CereProc in Phase 3
        private ITTSProvider _provider;

        // Most recent result — Phase 3 lip sync reads Phonemes from here
        public TTSResult LastResult { get; private set; }

        // True while audio is playing
        public bool IsSpeaking => audioSource != null && audioSource.isPlaying;

        private void Awake()
        {
            // Instantiate eSpeak provider — this is the only line that changes
            // when swapping to CereProc (replace ESpeakProvider with CereProcProvider)
            _provider = new ESpeakProvider();

            if (audioSource == null)
                audioSource = GetComponent<AudioSource>();

            if (audioSource == null)
                Debug.LogError("[TTSManager] No AudioSource assigned or found. " +
                               "Add an AudioSource component to this GameObject.");
        }

        private void Start()
        {
            if (speakOnStart && !string.IsNullOrEmpty(testPhrase))
                Speak(testPhrase);
        }

        /// <summary>
        /// Synthesise and speak text. Non-blocking — returns immediately,
        /// audio plays asynchronously via coroutine.
        /// </summary>
        public void Speak(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            StartCoroutine(SpeakCoroutine(text));
        }

        private IEnumerator SpeakCoroutine(string text)
        {
            Debug.Log($"[TTSManager] Synthesising: '{text}'");

            // Run synthesis on background thread via async/await
            var task = _provider.SynthesiseAsync(text);

            // Wait for task to complete without blocking Unity's main thread
            yield return new WaitUntil(() => task.IsCompleted);

            if (task.IsFaulted || task.Result == null)
            {
                Debug.LogError("[TTSManager] Synthesis failed.");
                yield break;
            }

            TTSResult result = task.Result;
            LastResult = result;

            // Create Unity AudioClip from float samples
            AudioClip clip = AudioClip.Create(
                "tts_output",
                result.AudioSamples.Length / result.Channels,
                result.Channels,
                result.SampleRate,
                false
            );
            clip.SetData(result.AudioSamples, 0);

            // Play
            audioSource.clip = clip;
            audioSource.Play();

            Debug.Log($"[TTSManager] Playing {result.DurationSeconds:F2}s audio, " +
                      $"{result.Phonemes.Count} phonemes.");

            // Log phoneme timing for debug/verification
            foreach (var p in result.Phonemes)
                Debug.Log($"  Phoneme: {p}");
        }

        /// <summary>
        /// Stop speaking immediately. Phase 4 interrupt cascade calls this.
        /// </summary>
        public void Stop()
        {
            if (audioSource != null && audioSource.isPlaying)
                audioSource.Stop();
        }
    }
}
