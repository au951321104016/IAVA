using System.Collections;
using UnityEngine;
using IAVA.Character;

namespace IAVA.TTS
{
    /// <summary>
    /// Unity-side TTS manager — updated for Phase 3 to trigger lip sync.
    /// </summary>
    public class TTSManager : MonoBehaviour
    {
        [Header("Audio")]
        [SerializeField] private AudioSource audioSource;

        [Header("Lip Sync")]
        [SerializeField] private LipSyncController lipSyncController;

        [Header("Debug")]
        [SerializeField] private string testPhrase = "Hello, I am your virtual assistant.";
        [SerializeField] private bool speakOnStart = false;

        private ITTSProvider _provider;
        public TTSResult LastResult { get; private set; }
        public bool IsSpeaking => audioSource != null && audioSource.isPlaying;

        private void Awake()
        {
            _provider = new ESpeakProvider();

            if (audioSource == null)
                audioSource = GetComponent<AudioSource>();

            if (audioSource == null)
                Debug.LogError("[TTSManager] No AudioSource found.");
        }

        private void Start()
        {
            if (speakOnStart && !string.IsNullOrEmpty(testPhrase))
                Speak(testPhrase);
        }

        public void Speak(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            StartCoroutine(SpeakCoroutine(text));
        }

        private IEnumerator SpeakCoroutine(string text)
        {
            Debug.Log($"[TTSManager] Synthesising: '{text}'");

            var task = _provider.SynthesiseAsync(text);
            yield return new WaitUntil(() => task.IsCompleted);

            if (task.IsFaulted || task.Result == null)
            {
                Debug.LogError("[TTSManager] Synthesis failed.");
                yield break;
            }

            TTSResult result = task.Result;
            LastResult = result;

            AudioClip clip = AudioClip.Create(
                "tts_output",
                result.AudioSamples.Length / result.Channels,
                result.Channels,
                result.SampleRate,
                false
            );
            clip.SetData(result.AudioSamples, 0);

            audioSource.clip = clip;
            audioSource.Play();

            // Start lip sync in sync with audio playback
            if (lipSyncController != null)
                lipSyncController.StartLipSync(result.Phonemes);
            else
                Debug.LogWarning("[TTSManager] No LipSyncController assigned.");

            Debug.Log($"[TTSManager] Playing {result.DurationSeconds:F2}s, " +
                      $"{result.Phonemes.Count} phonemes.");
        }

        public void Stop()
        {
            if (audioSource != null && audioSource.isPlaying)
                audioSource.Stop();

            if (lipSyncController != null)
                lipSyncController.StopLipSync();
        }
    }
}
