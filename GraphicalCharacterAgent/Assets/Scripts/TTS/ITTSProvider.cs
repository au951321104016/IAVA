using System.Collections.Generic;
using System.Threading.Tasks;

namespace IAVA.TTS
{
    /// <summary>
    /// TTS abstraction layer (FR-02).
    /// Any TTS engine (eSpeak-NG, CereProc, etc.) implements this interface.
    /// The rest of the system (TTSManager, lip sync, API) only talks to this
    /// interface — swapping engines requires zero changes outside TTS/.
    ///
    /// SynthesiseAsync takes a text string and returns:
    ///   - audioData: raw PCM bytes (16-bit, mono, 22050Hz) ready for Unity AudioClip
    ///   - sampleRate: the sample rate of the audio
    ///   - phonemes: list of PhonemeEvents with timing for lip sync
    /// </summary>
    public interface ITTSProvider
    {
        /// <summary>
        /// Synthesise text to audio and phoneme timing.
        /// Returns null on failure (caller should handle gracefully).
        /// </summary>
        Task<TTSResult> SynthesiseAsync(string text);

        /// <summary>
        /// Human-readable name of this provider, for logging/debug.
        /// </summary>
        string ProviderName { get; }
    }

    /// <summary>
    /// Result returned by ITTSProvider.SynthesiseAsync.
    /// </summary>
    public class TTSResult
    {
        public float[]            AudioSamples;  // Unity AudioClip-ready float samples (-1 to 1)
        public int                SampleRate;    // e.g. 22050
        public int                Channels;      // 1 = mono
        public List<PhonemeEvent> Phonemes;      // timing data for lip sync
        public float              DurationSeconds;

        public TTSResult(float[] audioSamples, int sampleRate, int channels,
                         List<PhonemeEvent> phonemes, float durationSeconds)
        {
            AudioSamples    = audioSamples;
            SampleRate      = sampleRate;
            Channels        = channels;
            Phonemes        = phonemes;
            DurationSeconds = durationSeconds;
        }
    }
}
