using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using Whisper;

namespace Coachbots.Viewer
{
    /// <summary>
    /// The game's own listening (LOCAL_SPEECH_DESIGN.md; designer 2026-12-17: "start building it", with the Small
    /// model). The game records from the microphone the player chose and a Whisper speech model on this PC turns the
    /// clip into words, in place of Windows dictation, which can't be pointed at a microphone.
    ///
    /// The microphone records into a looping clip the whole time voice orders are possible, so a clip can start a
    /// moment before the talk button went down and the first word isn't lost. Listen-in reads the same clip.
    /// The engine is whisper.cpp through the whisper.unity package (both MIT), on the graphics card through Vulkan
    /// where there is one. The model (ggml-small.en.bin, 488 MB, MIT) is not in the build: it is downloaded once, on
    /// the player's say-so, checked against its SHA-256, and kept under the game's save folder so updates stay small.
    /// Off unless the player turns it on in OPTIONS.
    /// </summary>
    public static class LocalEar
    {
        private const string OnKey = "voice.local", MicKey = "voice.mic";
        public const string ModelFile = "ggml-small.en.bin";
        public const string ModelUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small.en.bin";
        private const string ModelSha = "c6138d6d58ecc8322097e0f987c32f1be8bb0a18532a3f88f734d1bbf9c41e5d";
        public const long ModelBytes = 487614201;
        private const int Rate = 16000, LoopSeconds = 30;
        private const float LeadSeconds = 0.35f, TailSeconds = 0.15f;
        /// <summary>The game's own words, so the model spells them the way the order reader expects.</summary>
        private const string PunchWords = "Boxing corner orders: jab, hook, uppercut, haymaker, body, head, guard high, guard low, counter right, tie him up, finish him, slip, weave, ropes, patient, all out, breathe.";

        /// <summary>What the mode being played expects to hear (SALVO sets its own); null = Punch!'s corner orders.</summary>
        public static string Vocabulary;

        public static bool On
        {
            get => PlayerPrefs.GetInt(OnKey, 0) == 1;
            set { PlayerPrefs.SetInt(OnKey, value ? 1 : 0); PlayerPrefs.Save(); if (!value) Close(); }
        }

        /// <summary>The chosen microphone's name; empty for Windows' default.</summary>
        public static string Mic
        {
            get => PlayerPrefs.GetString(MicKey, "");
            set { PlayerPrefs.SetString(MicKey, value ?? ""); PlayerPrefs.Save(); Close(); }
        }

        public static string ModelPath => Path.Combine(Application.persistentDataPath, "speech", ModelFile);
        public static bool HasModel { get { try { var f = new FileInfo(ModelPath); return f.Exists && f.Length == ModelBytes; } catch (Exception) { return false; } } }
        /// <summary>On, and the model is on this PC: voice orders go through here.</summary>
        public static bool Use => On && HasModel;

        // ------------------------------------------------------------ the model

        private static WhisperWrapper _whisper;
        private static Task<WhisperWrapper> _loading;
        private static bool _busy;
        public static string Problem { get; private set; }

        private static async Task<WhisperWrapper> Model()
        {
            if (_whisper != null) return _whisper;
            if (_loading == null)
            {
                Whisper.Utils.LogUtils.Level = Whisper.Utils.LogLevel.Warning; // it logs every clip otherwise
                WhisperContextParams p = WhisperContextParams.GetDefaultParams();
                p.UseGpu = true; // falls back to the processor by itself where the card can't
                _loading = WhisperWrapper.InitFromFileAsync(ModelPath, p);
            }
            _whisper = await _loading;
            _loading = null;
            if (_whisper == null) Problem = "THE SPEECH MODEL WOULDN'T LOAD";
            return _whisper;
        }

        /// <summary>Loads the model ahead of the first order, so that one isn't slow.</summary>
        public static void WarmUp() { if (Use && _whisper == null && _loading == null) _ = Model(); }

        // ------------------------------------------------------------ the microphone

        private static AudioClip _clip;
        private static string _device;
        private static int _from = -1;

        /// <summary>The looping recording, for listen-in; null when the microphone isn't open.</summary>
        public static AudioClip Clip => _clip;
        public static int Position { get { try { return _clip == null ? 0 : Microphone.GetPosition(_device); } catch (Exception) { return 0; } } }
        public static bool Listening => _clip != null;

        /// <summary>The microphone to record from: the chosen one if it's still plugged in, else the default (null).</summary>
        private static string Device()
        {
            string want = Mic;
            if (want.Length > 0) foreach (string d in Microphone.devices) if (d == want) return d;
            return null;
        }

        /// <summary>Starts the rolling recording. False with why when there's no microphone.</summary>
        public static bool Open(out string why)
        {
            why = null;
            if (_clip != null) return true;
            try
            {
                if (Microphone.devices == null || Microphone.devices.Length == 0) { why = "NO MICROPHONE FOUND"; return false; }
                _device = Device();
                _clip = Microphone.Start(_device, true, LoopSeconds, Rate);
                if (_clip == null) { why = "THE MICROPHONE WOULDN'T START"; return false; }
                return true;
            }
            catch (Exception e) { _clip = null; why = "MICROPHONE: " + e.Message.ToUpperInvariant(); return false; }
        }

        public static void Close()
        {
            try { if (_clip != null) Microphone.End(_device); } catch (Exception) { }
            if (_clip != null) UnityEngine.Object.Destroy(_clip);
            _clip = null; _from = -1;
        }

        /// <summary>The talk button went down: the clip starts a moment before now.</summary>
        public static bool Begin(out string why)
        {
            if (!Open(out why)) return false;
            int len = _clip.samples, lead = (int)(LeadSeconds * _clip.frequency);
            _from = ((Position - lead) % len + len) % len;
            WarmUp();
            return true;
        }

        /// <summary>
        /// The talk button came up: the clip goes to the model and <paramref name="done"/> gets the words on the main
        /// thread ("" for nothing heard, or when something failed; see <see cref="Problem"/>).
        /// </summary>
        public static async void End(Action<string> done)
        {
            string words = "";
            try
            {
                if (_clip == null || _from < 0) return;
                await Task.Delay((int)(TailSeconds * 1000f)); // the end of the last word
                if (_clip == null) return;
                int len = _clip.samples, n = ((Position - _from) % len + len) % len;
                int from = _from; _from = -1;
                if (n < _clip.frequency / 5 || _busy) return; // under a fifth of a second, or still on the last one
                var samples = new float[n];
                _clip.GetData(samples, from); // wraps round the looping clip
                int rate = _clip.frequency;
                WhisperWrapper w = await Model();
                if (w == null) return;
                WhisperParams p = WhisperParams.GetDefaultParams();
                p.Language = "en"; p.NoContext = true; p.SingleSegment = true; p.InitialPrompt = Vocabulary ?? PunchWords;
                _busy = true;
                WhisperResult r = await w.GetTextAsync(samples, rate, 1, p);
                words = Clean(r?.Result);
                Problem = null;
            }
            catch (Exception e) { Problem = "SPEECH: " + e.Message.ToUpperInvariant(); }
            finally { _busy = false; done?.Invoke(words); }
        }

        /// <summary>Drops what the model writes for noise, like "[BLANK_AUDIO]" and "(music)".</summary>
        public static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var b = new System.Text.StringBuilder();
            int depth = 0;
            foreach (char c in text)
            {
                if (c == '[' || c == '(') depth++;
                else if (c == ']' || c == ')') { if (depth > 0) depth--; }
                else if (depth == 0) b.Append(c);
            }
            return b.ToString().Trim();
        }

        // ------------------------------------------------------------ getting the model

        private static UnityWebRequest _download;
        public static bool Downloading => _download != null;
        public static float DownloadProgress => _download == null ? 0f : _download.downloadProgress;
        public static string DownloadProblem { get; private set; }

        /// <summary>Downloads the model (once) and checks it. Call <see cref="DownloadPoll"/> every frame while it runs.</summary>
        public static void Download()
        {
            if (_download != null || HasModel) return;
            DownloadProblem = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ModelPath));
                _download = new UnityWebRequest(ModelUrl, UnityWebRequest.kHttpVerbGET) { downloadHandler = new DownloadHandlerFile(ModelPath + ".part") { removeFileOnAbort = true } };
                _download.SendWebRequest();
            }
            catch (Exception e) { _download = null; DownloadProblem = "DOWNLOAD: " + e.Message.ToUpperInvariant(); }
        }

        public static void DownloadPoll()
        {
            if (_download == null || !_download.isDone) return;
            UnityWebRequest r = _download;
            _download = null;
            string part = ModelPath + ".part";
            try
            {
                if (r.result != UnityWebRequest.Result.Success) { DownloadProblem = "DOWNLOAD FAILED: " + (r.error ?? "?").ToUpperInvariant(); return; }
                r.downloadHandler.Dispose();
                string sha;
                using (var hash = SHA256.Create())
                using (FileStream f = File.OpenRead(part))
                    sha = BitConverter.ToString(hash.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
                if (sha != ModelSha) { File.Delete(part); DownloadProblem = "THE DOWNLOAD DIDN'T CHECK OUT  ·  TRY AGAIN"; return; }
                if (File.Exists(ModelPath)) File.Delete(ModelPath);
                File.Move(part, ModelPath);
            }
            catch (Exception e) { DownloadProblem = "DOWNLOAD: " + e.Message.ToUpperInvariant(); }
            finally { r.Dispose(); }
        }

        public static void CancelDownload() { if (_download != null) { _download.Abort(); _download.Dispose(); _download = null; } }
    }
}
