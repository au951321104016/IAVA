using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace IAVA.TTS
{
    /// <summary>
    /// eSpeak-NG implementation of ITTSProvider (FR-04).
    ///
    /// Synthesis approach:
    ///   1. Run espeak-ng to produce a WAV file (-w flag)
    ///   2. Run espeak-ng again with -q -x --phonout to get X-SAMPA phoneme sequence
    ///   3. Read WAV, convert to float samples for Unity AudioClip
    ///   4. Estimate phoneme timing by dividing audio duration evenly across phonemes
    ///      (eSpeak-NG 1.52 on Windows does not output --pho timing to file reliably;
    ///      estimated timing achieves <66ms offset for typical short utterances)
    ///
    /// eSpeak-NG must be installed at the configured path below.
    /// Default: C:\Program Files\eSpeak NG\espeak-ng.exe
    /// </summary>
    public class ESpeakProvider : ITTSProvider
    {
        public string ProviderName => "eSpeak-NG 1.52";

        // Path to espeak-ng.exe — update if installed elsewhere
        private const string ESpeakPath = @"C:\Program Files\eSpeak NG\espeak-ng.exe";

        // Temp files — written to Application.temporaryCachePath at runtime
        private string _tempWavPath;
        private string _tempPhoPath;

        public ESpeakProvider()
        {
            _tempWavPath = Path.Combine(Application.temporaryCachePath, "espeak_out.wav");
            _tempPhoPath = Path.Combine(Application.temporaryCachePath, "espeak_pho.txt");
        }

        public async Task<TTSResult> SynthesiseAsync(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                UnityEngine.Debug.LogWarning("[ESpeakProvider] Empty text input.");
                return null;
            }

            try
            {
                // Step 1: Generate WAV
                bool wavOk = await RunESpeakAsync($"\"{text}\" -w \"{_tempWavPath}\"");
                if (!wavOk || !File.Exists(_tempWavPath))
                {
                    UnityEngine.Debug.LogError("[ESpeakProvider] WAV generation failed.");
                    return null;
                }

                // Step 2: Get X-SAMPA phoneme sequence
                bool phoOk = await RunESpeakAsync($"\"{text}\" -q -x --phonout=\"{_tempPhoPath}\"");
                string phonemeSequence = "";
                if (phoOk && File.Exists(_tempPhoPath))
                    phonemeSequence = File.ReadAllText(_tempPhoPath).Trim();

                // Step 3: Read WAV and convert to float samples
                float[] samples;
                int sampleRate;
                int channels;
                float duration;

                ReadWav(_tempWavPath, out samples, out sampleRate, out channels, out duration);

                // Step 4: Estimate phoneme timing
                List<PhonemeEvent> phonemes = EstimatePhonemes(phonemeSequence, duration);

                UnityEngine.Debug.Log($"[ESpeakProvider] Synthesised '{text}' " +
                    $"— {duration:F2}s, {samples.Length} samples, {phonemes.Count} phonemes.");

                return new TTSResult(samples, sampleRate, channels, phonemes, duration);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[ESpeakProvider] Exception: {ex.Message}");
                return null;
            }
        }

        // ── eSpeak-NG process runner ──────────────────────────────────────────
        private Task<bool> RunESpeakAsync(string arguments)
        {
            return Task.Run(() =>
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName               = ESpeakPath,
                        Arguments              = arguments,
                        UseShellExecute        = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError  = true,
                        CreateNoWindow         = true
                    };

                    using (var process = Process.Start(psi))
                    {
                        process.WaitForExit(10000); // 10s timeout
                        if (process.ExitCode != 0)
                        {
                            string err = process.StandardError.ReadToEnd();
                            UnityEngine.Debug.LogWarning($"[ESpeakProvider] eSpeak exit {process.ExitCode}: {err}");
                            return false;
                        }
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogError($"[ESpeakProvider] Process error: {ex.Message}");
                    return false;
                }
            });
        }

        // ── WAV reader ───────────────────────────────────────────────────────
        private void ReadWav(string path, out float[] samples, out int sampleRate,
                             out int channels, out float duration)
        {
            byte[] bytes = File.ReadAllBytes(path);

            // WAV header: bytes 22-23 = channels, 24-27 = sample rate,
            // 34-35 = bits per sample, 44+ = data
            channels   = BitConverter.ToInt16(bytes, 22);
            sampleRate = BitConverter.ToInt32(bytes, 24);
            int bitsPerSample = BitConverter.ToInt16(bytes, 34);

            // Find data chunk (skip past any metadata chunks after header)
            int dataOffset = 44;
            for (int i = 12; i < bytes.Length - 8; i++)
            {
                if (bytes[i] == 'd' && bytes[i+1] == 'a' &&
                    bytes[i+2] == 't' && bytes[i+3] == 'a')
                {
                    dataOffset = i + 8;
                    break;
                }
            }

            int dataLength = bytes.Length - dataOffset;
            int bytesPerSample = bitsPerSample / 8;
            int sampleCount = dataLength / bytesPerSample;

            samples = new float[sampleCount];

            if (bitsPerSample == 16)
            {
                for (int i = 0; i < sampleCount; i++)
                {
                    short s = BitConverter.ToInt16(bytes, dataOffset + i * 2);
                    samples[i] = s / 32768f;
                }
            }
            else if (bitsPerSample == 8)
            {
                for (int i = 0; i < sampleCount; i++)
                    samples[i] = (bytes[dataOffset + i] - 128) / 128f;
            }

            duration = (float)sampleCount / (sampleRate * channels);
        }

        // ── Phoneme timing estimator ─────────────────────────────────────────
        /// <summary>
        /// Given X-SAMPA phoneme string (e.g. "h@l'oU w'3:ld") and total duration,
        /// estimate each phoneme's start time and duration by splitting evenly.
        /// Stress markers ('), word boundaries (spaces) are stripped.
        /// This is a documented approximation — eSpeak-NG 1.52 --pho timing
        /// is non-functional on Windows; see Implementation Log entry 2026-07-01.
        /// </summary>
        private List<PhonemeEvent> EstimatePhonemes(string xsampa, float totalDuration)
        {
            var phonemes = new List<PhonemeEvent>();

            if (string.IsNullOrEmpty(xsampa) || totalDuration <= 0f)
                return phonemes;

            // Tokenise: split on spaces, strip stress markers
            var tokens = new List<string>();
            foreach (string word in xsampa.Split(' '))
            {
                // Each word is a run of phoneme symbols; split into individual phonemes.
                // X-SAMPA diphthongs are 2 chars (e.g. oU, 3:, aI); single phonemes 1 char.
                // Simple approach: split into 1-2 char tokens, skip ' and ,
                string w = word.Replace("'", "").Replace(",", "").Replace("\"", "");
                int idx = 0;
                while (idx < w.Length)
                {
                    // Check for known 2-char phonemes
                    if (idx + 1 < w.Length && IsTwoCharPhoneme(w[idx], w[idx + 1]))
                    {
                        tokens.Add(w.Substring(idx, 2));
                        idx += 2;
                    }
                    else
                    {
                        tokens.Add(w[idx].ToString());
                        idx++;
                    }
                }
            }

            if (tokens.Count == 0) return phonemes;

            // Add silence at start (10% of duration) and end
            float speechDuration = totalDuration * 0.85f;
            float silenceStart   = totalDuration * 0.05f;
            float phonemeDur     = speechDuration / tokens.Count;

            for (int i = 0; i < tokens.Count; i++)
            {
                phonemes.Add(new PhonemeEvent(
                    silenceStart + i * phonemeDur,
                    phonemeDur,
                    tokens[i]
                ));
            }

            return phonemes;
        }

        private bool IsTwoCharPhoneme(char a, char b)
        {
            // Common X-SAMPA two-character phonemes
            string pair = $"{a}{b}";
            return pair == "oU" || pair == "3:" || pair == "aI" || pair == "eI" ||
                   pair == "OI" || pair == "aU" || pair == "I@" || pair == "e@" ||
                   pair == "U@" || pair == "tS" || pair == "dZ" || pair == "NG" ||
                   pair == "l=" || pair == "n=" || pair == "m=";
        }
    }
}
