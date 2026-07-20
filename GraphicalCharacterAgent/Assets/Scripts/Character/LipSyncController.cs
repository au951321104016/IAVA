using System.Collections.Generic;
using UnityEngine;
using IAVA.TTS;

namespace IAVA.Character
{
    /// <summary>
    /// Phase 3 — FR-05: Viseme-based lip synchronisation.
    ///
    /// Reads PhonemeEvent list from TTSManager.LastResult and drives
    /// Head_Mesh blendshapes through AnimationPriorityManager on the
    /// LipSync channel (priority 2, overrides Idle, yields to Interrupt).
    ///
    /// Implementation:
    ///   - X-SAMPA phoneme → Oculus OVR viseme blendshape name lookup table
    ///   - Single-phoneme lookahead blending (FR-05):
    ///       0% to 70% of phoneme duration → lerp toward current viseme
    ///       70% to 100% of phoneme duration → lerp toward next viseme
    ///   - Bilabial dominance weighting (FR-05):
    ///       /p/, /b/, /m/ phonemes force weight 1.0 (full lip closure)
    ///
    /// Attach to CharacterRig alongside TTSManager.
    /// </summary>
    public class LipSyncController : MonoBehaviour
    {
        [Header("Dependencies")]
        [SerializeField] private AnimationPriorityManager priorityManager;
        [SerializeField] private TTSManager ttsManager;

        [Header("Blending")]
        [SerializeField] [Range(0f, 1f)] private float lookaheadThreshold = 0.7f;
        [SerializeField] [Range(0f, 1f)] private float visemeMaxWeight    = 1.0f;

        // Current playback state
        private List<PhonemeEvent> _phonemes;
        private int   _currentIndex = -1;
        private float _speechStartTime;
        private bool  _isPlaying;

        // All viseme blendshape names on this model — cleared each frame
        private static readonly string[] AllVisemeShapes =
        {
            "viseme_sil", "viseme_PP", "viseme_FF", "viseme_TH", "viseme_DD",
            "viseme_kk",  "viseme_CH", "viseme_SS", "viseme_nn", "viseme_RR",
            "viseme_aa",  "viseme_E",  "viseme_I",  "viseme_O",  "viseme_U",
            "mouthOpen",  "jawOpen"
        };

        // X-SAMPA phoneme → Oculus OVR viseme blendshape name
        // Avaturn T2 Head_Mesh uses the Oculus viseme naming convention.
        // Reference: https://developer.oculus.com/documentation/unity/audio-ovrlipsync-viseme-reference/
        private static readonly Dictionary<string, string> PhonemeToViseme =
            new Dictionary<string, string>
        {
            // Silence / pause
            { "_",   "viseme_sil" },
            { "pau", "viseme_sil" },

            // Bilabials — PP viseme (full lip closure)
            // These get dominance weight 1.0 per FR-05
            { "p",   "viseme_PP" },
            { "b",   "viseme_PP" },
            { "m",   "viseme_PP" },

            // Labiodentals — FF viseme
            { "f",   "viseme_FF" },
            { "v",   "viseme_FF" },

            // Dentals — TH viseme
            { "T",   "viseme_TH" },  // θ (think)
            { "D",   "viseme_TH" },  // ð (this)

            // Alveolars — DD viseme
            { "t",   "viseme_DD" },
            { "d",   "viseme_DD" },
            { "n",   "viseme_nn" },
            { "l",   "viseme_DD" },
            { "l=",  "viseme_DD" },
            { "L",   "viseme_DD" },

            // Sibilants — SS/CH viseme
            { "s",   "viseme_SS" },
            { "z",   "viseme_SS" },
            { "S",   "viseme_CH" },  // ʃ (shoe)
            { "Z",   "viseme_CH" },  // ʒ (measure)
            { "tS",  "viseme_CH" },  // tʃ (church)
            { "dZ",  "viseme_CH" },  // dʒ (judge)

            // Velars — kk viseme
            { "k",   "viseme_kk" },
            { "g",   "viseme_kk" },
            { "N",   "viseme_nn" },  // ŋ (sing)
            { "NG",  "viseme_nn" },

            // Approximants — RR viseme
            { "r",   "viseme_RR" },
            { "w",   "viseme_RR" },
            { "j",   "viseme_I"  },  // y (yes)

            // Glottal
            { "h",   "viseme_sil" }, // h is near-silent visually

            // Vowels — mapped to Oculus vowel visemes
            { "i",   "viseme_I"  },  // ee (feet)
            { "I",   "viseme_I"  },  // i (bit)
            { "e",   "viseme_E"  },  // e (bed)
            { "E",   "viseme_E"  },  // ɛ
            { "@",   "viseme_E"  },  // ə (schwa) — mid-neutral
            { "3",   "viseme_E"  },  // ɜ (bird)
            { "3:",  "viseme_E"  },  // ɜː (bird, long)
            { "a",   "viseme_aa" },  // a (cat)
            { "A",   "viseme_aa" },  // ɑ (father)
            { "A:",  "viseme_aa" },
            { "o",   "viseme_O"  },  // o
            { "O",   "viseme_O"  },  // ɔ (thought)
            { "O:",  "viseme_O"  },
            { "u",   "viseme_U"  },  // oo (boot)
            { "U",   "viseme_U"  },  // ʊ (book)

            // Diphthongs
            { "eI",  "viseme_E"  },  // ay (say)
            { "aI",  "viseme_aa" },  // eye
            { "OI",  "viseme_O"  },  // oy (boy)
            { "oU",  "viseme_O"  },  // oh (go) — X-SAMPA for British RP /əʊ/
            { "aU",  "viseme_aa" },  // ow (now)
            { "I@",  "viseme_I"  },  // ear
            { "e@",  "viseme_E"  },  // air
            { "U@",  "viseme_U"  },  // poor

            // Syllabic consonants
            { "n=",  "viseme_nn" },
            { "m=",  "viseme_PP" },

            // Punctuation/misc that eSpeak sometimes outputs
            { ":",   "viseme_sil" },
            { "'",   "viseme_sil" },
            { "#",   "viseme_sil" },
            { "`",   "viseme_sil" },  // secondary stress marker
        };

        // Bilabial phonemes that get dominance weight 1.0
        private static readonly HashSet<string> BiabialPhonemes =
            new HashSet<string> { "p", "b", "m", "m=" };

        private void Update()
        {
            if (!_isPlaying) return;

            float elapsed = Time.time - _speechStartTime;
            UpdateLipSync(elapsed);
        }

        /// <summary>
        /// Start lip sync playback for the most recent TTSResult.
        /// Called by TTSManager when speech begins, or call manually.
        /// </summary>
        public void StartLipSync(List<PhonemeEvent> phonemes)
        {
            if (phonemes == null || phonemes.Count == 0)
            {
                Debug.LogWarning("[LipSyncController] No phonemes to play.");
                return;
            }

            _phonemes        = phonemes;
            _currentIndex    = 0;
            _speechStartTime = Time.time;
            _isPlaying       = true;

            Debug.Log($"[LipSyncController] Starting lip sync: {phonemes.Count} phonemes.");
        }

        /// <summary>
        /// Stop lip sync and return mouth to neutral.
        /// Called by interrupt cascade (Phase 4).
        /// </summary>
        public void StopLipSync()
        {
            _isPlaying     = false;
            _currentIndex  = -1;
            _phonemes      = null;

            // Clear all viseme shapes
            if (priorityManager != null)
            {
                foreach (string shape in AllVisemeShapes)
                    priorityManager.ClearRequest(AnimationChannel.LipSync, shape);
            }
        }

        private void UpdateLipSync(float elapsed)
        {
            if (_phonemes == null || _currentIndex >= _phonemes.Count)
            {
                StopLipSync();
                return;
            }

            // Advance to the correct phoneme for current time
            while (_currentIndex < _phonemes.Count - 1 &&
                   elapsed >= _phonemes[_currentIndex].TimeSeconds +
                               _phonemes[_currentIndex].DurationSeconds)
            {
                _currentIndex++;
            }

            PhonemeEvent current = _phonemes[_currentIndex];

            // Check if we've passed the last phoneme
            if (elapsed > current.TimeSeconds + current.DurationSeconds &&
                _currentIndex >= _phonemes.Count - 1)
            {
                StopLipSync();
                return;
            }

            // Position within current phoneme (0 to 1)
            float phonemeElapsed = elapsed - current.TimeSeconds;
            float progress = Mathf.Clamp01(
                current.DurationSeconds > 0f
                    ? phonemeElapsed / current.DurationSeconds
                    : 1f
            );

            // Get current and next viseme
            string currentViseme = GetViseme(current.Phoneme);
            string nextViseme    = _currentIndex + 1 < _phonemes.Count
                ? GetViseme(_phonemes[_currentIndex + 1].Phoneme)
                : "viseme_sil";

            // Bilabial dominance: force full weight, no blending
            if (BiabialPhonemes.Contains(current.Phoneme))
            {
                ApplySingleViseme(currentViseme, visemeMaxWeight);
                return;
            }

            // Single-phoneme lookahead blending (FR-05)
            // 0→lookaheadThreshold: lerp 0→1 toward current viseme
            // lookaheadThreshold→1: lerp 1→0 current, lerp 0→1 next
            if (progress < lookaheadThreshold)
            {
                float t = progress / lookaheadThreshold;
                ApplySingleViseme(currentViseme, Mathf.Lerp(0f, visemeMaxWeight, t));
            }
            else
            {
                float t = (progress - lookaheadThreshold) / (1f - lookaheadThreshold);
                ClearAllVisemes();
                // Blend current out, next in
                priorityManager.SubmitRequest(AnimationChannel.LipSync,
                    currentViseme, Mathf.Lerp(visemeMaxWeight, 0f, t));
                if (currentViseme != nextViseme)
                    priorityManager.SubmitRequest(AnimationChannel.LipSync,
                        nextViseme, Mathf.Lerp(0f, visemeMaxWeight, t));
            }
        }

        private string GetViseme(string phoneme)
        {
            if (PhonemeToViseme.TryGetValue(phoneme, out string viseme))
                return viseme;
            // Unknown phoneme — default to neutral
            Debug.LogWarning($"[LipSyncController] Unknown phoneme '{phoneme}', defaulting to sil.");
            return "viseme_sil";
        }

        private void ApplySingleViseme(string visemeName, float weight)
        {
            ClearAllVisemes();
            if (visemeName != "viseme_sil")
                priorityManager.SubmitRequest(AnimationChannel.LipSync, visemeName, weight);
        }

        private void ClearAllVisemes()
        {
            foreach (string shape in AllVisemeShapes)
                priorityManager.ClearRequest(AnimationChannel.LipSync, shape);
        }
    }
}
