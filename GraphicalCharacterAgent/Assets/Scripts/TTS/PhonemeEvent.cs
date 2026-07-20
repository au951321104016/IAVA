namespace IAVA.TTS
{
    /// <summary>
    /// A single phoneme event produced by a TTS provider.
    /// TimeSeconds: when this phoneme starts, relative to audio start.
    /// DurationSeconds: how long this phoneme lasts.
    /// Phoneme: X-SAMPA symbol (e.g. "h", "@", "l", "oU", "w", "3:", "ld")
    /// Used by the lip sync system (Phase 3) to drive viseme blendshapes
    /// with single-phoneme lookahead blending per FR-05.
    /// </summary>
    public class PhonemeEvent
    {
        public float TimeSeconds;
        public float DurationSeconds;
        public string Phoneme;

        public PhonemeEvent(float timeSeconds, float durationSeconds, string phoneme)
        {
            TimeSeconds      = timeSeconds;
            DurationSeconds  = durationSeconds;
            Phoneme          = phoneme;
        }

        public override string ToString()
        {
            return $"[{TimeSeconds:F3}s +{DurationSeconds:F3}s] '{Phoneme}'";
        }
    }
}
