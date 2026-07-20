using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace IAVA.TTS
{
    /// <summary>
    /// Updated ESpeakProvider — uses Kokoro TTS server (localhost:5001) for
    /// high-quality natural female audio, and eSpeak-NG for phoneme timing.
    /// Falls back to eSpeak-NG audio if Kokoro server is unavailable.
    /// </summary>
    public class ESpeakProvider : ITTSProvider
    {
        public string ProviderName => "Kokoro (af_heart) + eSpeak-NG phonemes";

        private const string ESpeakPath     = @"C:\Program Files\eSpeak NG\espeak-ng.exe";
        private const string KokoroServerUrl = "http://localhost:5001/synthesise";
        private const string KokoroVoice    = "af_heart";

        private string _tempPhoPath;
        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        public ESpeakProvider()
        {
            _tempPhoPath = Path.Combine(Application.temporaryCachePath, "espeak_pho.txt");
        }

        public async Task<TTSResult> SynthesiseAsync(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                UnityEngine.Debug.LogWarning("[ESpeakProvider] Empty text.");
                return null;
            }

            try
            {
                // Step 1: Get audio from Kokoro server
                string wavPath = null;
                float  duration = 0f;
                bool   kokoroOk = false;

                try
                {
                    string json    = $"{{\"text\":\"{EscapeJson(text)}\",\"voice\":\"{KokoroVoice}\"}}";
                    var    content = new StringContent(json, Encoding.UTF8, "application/json");
                    var    resp    = await _http.PostAsync(KokoroServerUrl, content);

                    if (resp.IsSuccessStatusCode)
                    {
                        string body   = await resp.Content.ReadAsStringAsync();
                        wavPath       = ExtractJsonString(body, "wav_path");
                        string durStr = ExtractJsonString(body, "duration");
                        float.TryParse(durStr, System.Globalization.NumberStyles.Float,
                                       System.Globalization.CultureInfo.InvariantCulture, out duration);
                        kokoroOk = !string.IsNullOrEmpty(wavPath) && File.Exists(wavPath);
                    }
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogWarning($"[ESpeakProvider] Kokoro unavailable: {ex.Message}. Falling back to eSpeak-NG.");
                }

                // Step 2: Get phoneme sequence from eSpeak-NG
                string phonemeSequence = "";
                bool phoOk = await RunESpeakAsync($"\"{text}\" -q -x --phonout=\"{_tempPhoPath}\" -v en+f3");
                if (phoOk && File.Exists(_tempPhoPath))
                    phonemeSequence = File.ReadAllText(_tempPhoPath).Trim();

                // Step 3: Read WAV (Kokoro or eSpeak fallback)
                float[] samples;
                int     sampleRate;
                int     channels;

                if (kokoroOk)
                {
                    ReadWav(wavPath, out samples, out sampleRate, out channels, out duration);
                    UnityEngine.Debug.Log($"[ESpeakProvider] Kokoro audio: {duration:F2}s");
                }
                else
                {
                    // eSpeak-NG fallback
                    string tempWav = Path.Combine(Application.temporaryCachePath, "espeak_out.wav");
                    await RunESpeakAsync($"\"{text}\" -w \"{tempWav}\" -v en+f3");
                    ReadWav(tempWav, out samples, out sampleRate, out channels, out duration);
                    UnityEngine.Debug.Log($"[ESpeakProvider] eSpeak fallback audio: {duration:F2}s");
                }

                // Step 4: Estimate phoneme timing
                List<PhonemeEvent> phonemes = EstimatePhonemes(phonemeSequence, duration);

                UnityEngine.Debug.Log($"[ESpeakProvider] '{text}' — {duration:F2}s, {phonemes.Count} phonemes.");
                return new TTSResult(samples, sampleRate, channels, phonemes, duration);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[ESpeakProvider] Exception: {ex.Message}");
                return null;
            }
        }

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
                    using (var p = Process.Start(psi))
                    {
                        p.WaitForExit(10000);
                        return p.ExitCode == 0;
                    }
                }
                catch { return false; }
            });
        }

        private void ReadWav(string path, out float[] samples, out int sampleRate,
                             out int channels, out float duration)
        {
            byte[] bytes = File.ReadAllBytes(path);
            channels   = BitConverter.ToInt16(bytes, 22);
            sampleRate = BitConverter.ToInt32(bytes, 24);
            int bitsPerSample = BitConverter.ToInt16(bytes, 34);

            int dataOffset = 44;
            for (int i = 12; i < bytes.Length - 8; i++)
            {
                if (bytes[i]=='d' && bytes[i+1]=='a' && bytes[i+2]=='t' && bytes[i+3]=='a')
                { dataOffset = i + 8; break; }
            }

            int dataLength    = bytes.Length - dataOffset;
            int bytesPerSample = bitsPerSample / 8;
            int sampleCount   = dataLength / bytesPerSample;
            samples = new float[sampleCount];

            if (bitsPerSample == 16)
                for (int i = 0; i < sampleCount; i++)
                    samples[i] = BitConverter.ToInt16(bytes, dataOffset + i * 2) / 32768f;
            else if (bitsPerSample == 8)
                for (int i = 0; i < sampleCount; i++)
                    samples[i] = (bytes[dataOffset + i] - 128) / 128f;

            duration = (float)sampleCount / (sampleRate * channels);
        }

        private List<PhonemeEvent> EstimatePhonemes(string xsampa, float totalDuration)
        {
            var phonemes = new List<PhonemeEvent>();
            if (string.IsNullOrEmpty(xsampa) || totalDuration <= 0f) return phonemes;

            var tokens = new List<string>();
            foreach (string word in xsampa.Split(new char[]{' ','\n','\r','\t'},
                     System.StringSplitOptions.RemoveEmptyEntries))
            {
                string w = word.Replace("'","").Replace(",","").Replace("\"","");
                int idx = 0;
                while (idx < w.Length)
                {
                    if (idx + 1 < w.Length && IsTwoCharPhoneme(w[idx], w[idx+1]))
                    { tokens.Add(w.Substring(idx, 2)); idx += 2; }
                    else
                    {
                        string tok = w[idx].ToString();
                        if (tok != "'" && tok != "," && tok != "\"" && tok != "`")
                            tokens.Add(tok);
                        idx++;
                    }
                }
            }

            if (tokens.Count == 0) return phonemes;

            float speechDuration = totalDuration * 0.85f;
            float silenceStart   = totalDuration * 0.05f;
            float phonemeDur     = speechDuration / tokens.Count;

            for (int i = 0; i < tokens.Count; i++)
                phonemes.Add(new PhonemeEvent(silenceStart + i * phonemeDur, phonemeDur, tokens[i]));

            return phonemes;
        }

        private bool IsTwoCharPhoneme(char a, char b)
        {
            string p = $"{a}{b}";
            return p=="oU"||p=="3:"||p=="aI"||p=="eI"||p=="OI"||p=="aU"||
                   p=="I@"||p=="e@"||p=="U@"||p=="tS"||p=="dZ"||p=="NG"||p=="l="||p=="n="||p=="m=";
        }

        private string EscapeJson(string s) =>
            s?.Replace("\\","\\\\").Replace("\"","\\\"").Replace("\n"," ").Replace("\r"," ") ?? "";

        private string ExtractJsonString(string json, string key)
        {
            string search = $"\"{key}\"";
            int ki = json.IndexOf(search, StringComparison.OrdinalIgnoreCase);
            if (ki < 0) return "";
            int ci = json.IndexOf(':', ki + search.Length);
            if (ci < 0) return "";
            int vs = ci + 1;
            while (vs < json.Length && json[vs] == ' ') vs++;
            if (vs >= json.Length) return "";
            if (json[vs] == '"')
            {
                int end = json.IndexOf('"', vs + 1);
                return end < 0 ? "" : json.Substring(vs + 1, end - vs - 1);
            }
            int ve = vs;
            while (ve < json.Length && json[ve] != ',' && json[ve] != '}') ve++;
            return json.Substring(vs, ve - vs).Trim();
        }
    }
}
