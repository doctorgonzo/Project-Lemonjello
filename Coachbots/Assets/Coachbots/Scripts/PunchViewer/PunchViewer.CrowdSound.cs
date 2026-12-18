using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Coachbots.Audio;
using Coachbots.Punch;
using UnityEngine;

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// The house out loud (phase 12): name chants for a fighter the house is behind, boos, the slow handclap, a gasp at a
    /// big miss, and the crowd counting along with a knockdown. Every voice is the same 8-bit speech as the corners,
    /// layered a few times over at different pitches so it sounds like a crowd.
    /// </summary>
    public sealed partial class PunchViewer
    {
        /// <summary>Everything the crowd says (bed, boos, claps, chants, the count), against the rest of the sound: designer 2026-12-17, "turn them down by like 60%".</summary>
        private const float CrowdVolume = 0.4f;

        private const int CrowdVoices = 7;
        private AudioSource _chantOut, _booOut, _clapOut;
        private readonly Dictionary<string, AudioClip> _crowdClips = new Dictionary<string, AudioClip>();
        private int _crowdEvents, _lastCount = -1, _hayTick = -1, _hayFighter = -1;
        private float _nextChantAt, _nextClapAt;
        private int _chantSide = -1, _chantBeat;

        private void SetUpCrowdSound()
        {
            _chantOut = gameObject.AddComponent<AudioSource>(); _chantOut.playOnAwake = false;
            _booOut = gameObject.AddComponent<AudioSource>(); _booOut.playOnAwake = false; _booOut.loop = true; _booOut.volume = 0f;
            _clapOut = gameObject.AddComponent<AudioSource>(); _clapOut.playOnAwake = false;
        }

        /// <summary>A new fight: the old fighters' chants go.</summary>
        private void ResetCrowdSound()
        {
            _crowdEvents = 0; _lastCount = -1; _hayTick = -1; _chantSide = -1;
            foreach (var kv in _crowdClips) if (kv.Key.StartsWith("chant:")) Destroy(kv.Value);
            var keep = new Dictionary<string, AudioClip>();
            foreach (var kv in _crowdClips) if (!kv.Key.StartsWith("chant:")) keep[kv.Key] = kv.Value;
            _crowdClips.Clear();
            foreach (var kv in keep) _crowdClips[kv.Key] = kv.Value;
            WarmCrowdSound();
        }

        private void UpdateCrowdSound()
        {
            if (_chantOut == null || _match == null || _screen != Screen.Fight) { if (_booOut != null) _booOut.volume = 0f; return; }
            PunchCrowd h = _match.Crowd;
            float vol = _soundVolume * CrowdVolume * CrowdDuck * (_inCorner ? 0.5f : 1f);

            // Boos, under everything, as loud as the anger.
            if (_booOut.clip == null && (_booOut.clip = CrowdClip("boo")) != null) _booOut.Play();
            _booOut.volume = Mathf.MoveTowards(_booOut.volume, h.Angry * 0.55f * vol, Time.unscaledDeltaTime * 0.6f);

            // The slow handclap, on the meeples' beat.
            if (h.SlowHandclap && h.Angry < 0.5f && Time.time >= _nextClapAt)
            {
                _nextClapAt = Time.time + 1.25f;
                _clapOut.PlayOneShot(ClapClip(), 0.5f * vol);
            }

            // Events: a gasp at a big miss, the count.
            var ev = _match.Events;
            for (; _crowdEvents < ev.Count; _crowdEvents++)
            {
                PunchEvent e = ev[_crowdEvents];
                if (e.Type == PunchEventType.Haymaker) { _hayTick = e.Tick; _hayFighter = e.Fighter; }
                else if (e.Type == PunchEventType.HaymakerLanded) _hayTick = -1;
            }
            if (_hayTick >= 0 && _match.Tick - _hayTick > 40)
            {
                _hayTick = -1;
                House("gasp", 0.7f * vol);
            }
            int count = -1;
            foreach (PunchFighter f in _match.Fighters) if (f.State == FighterState.Down) count = f.Count;
            if (count != _lastCount)
            {
                if (count >= 1 && count <= 10) House("count" + count, 0.8f * vol);
                _lastCount = count;
            }
            if (count >= 0) return; // nothing else over the count

            // Chants: a fighter with most of the house (or a surge) gets his name, twice a bar.
            int side = -1;
            if (h.SurgeSide >= 0 && h.Support[h.SurgeSide] >= 0.6f) side = h.SurgeSide;
            else if (h.Support[0] >= 0.6f) side = 0;
            else if (h.Support[1] >= 0.6f) side = 1;
            if (side != _chantSide) { _chantSide = side; _chantBeat = 0; _nextChantAt = Time.time + 0.6f; }
            if (side >= 0 && h.Angry < 0.6f && !_match.IsOver && Time.time >= _nextChantAt)
            {
                _chantBeat++;
                _nextChantAt = Time.time + (_chantBeat % 4 == 0 ? 3.2f : 1.1f); // NAME! NAME! NAME! ... breath
                House("chant:" + LastName(_match.Fighters[side].Name), (0.35f + 0.4f * h.Support[side]) * vol);
            }
        }

        private static readonly string[] CountPhonemes =
        {
            "", "W AH1 N", "T UW1", "TH R IY1", "F AO1 R", "F AY1 V", "S IH1 K S", "S EH1 V AH N", "EY1 T", "N AY1 N", "T EH1 N",
        };

        /// <summary>What the crowd's sounds are made of, rendered off the main thread. (Seven voices each: made on first use, the first knockdown's count froze the picture.)</summary>
        private static readonly ConcurrentDictionary<string, float[]> _crowdWaves = new ConcurrentDictionary<string, float[]>();

        /// <summary>A fight starts: everything the house might say in it gets made now, on another thread.</summary>
        private void WarmCrowdSound()
        {
            var keys = new List<string> { "boo" };
            foreach (PunchFighter f in _match.Fighters) keys.Add("chant:" + LastName(f.Name));
            for (int i = 1; i <= 10; i++) keys.Add("count" + i);
            keys.Add("gasp");
            Task.Run(() => { foreach (string k in keys) if (!_crowdWaves.ContainsKey(k)) _crowdWaves[k] = CrowdWave(k); });
        }

        /// <summary>The house says it, if it's ready (the first seconds of the first fight are the only time it might not be).</summary>
        private void House(string key, float volume)
        {
            AudioClip c = CrowdClip(key);
            if (c != null) _chantOut.PlayOneShot(c, volume);
        }

        private AudioClip CrowdClip(string key)
        {
            if (_crowdClips.TryGetValue(key, out AudioClip c)) return c;
            if (!_crowdWaves.TryGetValue(key, out float[] wave)) return null;
            c = AudioClip.Create("punch-crowd-" + key, wave.Length, 1, Speech.Rate, false);
            c.SetData(wave, 0);
            _crowdClips[key] = c;
            return c;
        }

        private static float[] CrowdWave(string key)
        {
            if (key == "boo") return CrowdWave(key, "B UW1 UW1 UW1 UW1 UW1 UW1", false, 95f, 0.8f);
            if (key == "gasp") return CrowdWave(key, "OW1 OW1 OW1", true, 150f, 1.2f);
            if (key.StartsWith("count")) return CrowdWave(key, CountPhonemes[int.Parse(key.Substring(5))], false, 130f, 1.15f);
            string name = key.Substring("chant:".Length);
            return CrowdWave(key, name == "YOU" ? "L EH T S _ G OW1" : NamePhonemes(name), false, 120f, 1.05f); // the player's own fighter: "LET'S GO!"
        }

        /// <summary>A crowd saying it: the same words at several pitches and a few milliseconds apart, crunched to 8-bit.</summary>
        private static float[] CrowdWave(string key, string phonemes, bool whisper, float pitch, float speed)
        {
            string ph = Speech.Clean(phonemes) ?? Speech.Clean("AA1");
            float[] mix = null;
            for (int v = 0; v < CrowdVoices; v++)
            {
                float p = pitch * (0.7f + 0.09f * v) * (v % 2 == 0 ? 1f : 1.6f);
                float[] one = Speech.Say(ph, whisper || v % 3 == 2, key.GetHashCode() + v * 131, p, speed * (0.95f + 0.02f * v));
                int offset = (int)(Speech.Rate * 0.012f * v);
                if (mix == null) mix = new float[one.Length + offset * CrowdVoices];
                for (int i = 0; i < one.Length && i + offset < mix.Length; i++) mix[i + offset] += one[i];
            }
            float peak = 0.001f;
            foreach (float x in mix) peak = Mathf.Max(peak, Mathf.Abs(x));
            for (int i = 0; i < mix.Length; i++) mix[i] = mix[i] / peak * 0.8f;
            return Grunge(mix, key.GetHashCode());
        }

        private AudioClip ClapClip()
        {
            if (_crowdClips.TryGetValue("clap", out AudioClip c)) return c;
            int n = Speech.Rate / 5;
            var x = new float[n];
            var rng = new System.Random(7);
            // Many hands, nearly together: a smear of short noise bursts.
            for (int hand = 0; hand < 24; hand++)
            {
                int at = rng.Next(0, Speech.Rate / 30);
                for (int i = 0; i < 300 && at + i < n; i++) x[at + i] += (float)(rng.NextDouble() * 2 - 1) * Mathf.Exp(-i / 60f) * 0.12f;
            }
            c = AudioClip.Create("punch-crowd-clap", n, 1, Speech.Rate, false);
            c.SetData(x, 0);
            _crowdClips["clap"] = c;
            return c;
        }

        /// <summary>
        /// A rough reading of a name as speech sounds (the crowd's chant): English-ish letter rules, the first vowel
        /// stressed. Fine for an 8-bit crowd; not a dictionary.
        /// </summary>
        public static string NamePhonemes(string name)
        {
            string w = (name ?? "").ToUpperInvariant();
            var sb = new StringBuilder();
            bool stressed = false;
            void Add(string p, bool vowel = false)
            {
                if (vowel && !stressed) { p += "1"; stressed = true; }
                else if (vowel) p += "0";
                sb.Append(p).Append(' ');
            }
            for (int i = 0; i < w.Length; i++)
            {
                char a = w[i], b = i + 1 < w.Length ? w[i + 1] : ' ';
                string two = $"{a}{b}";
                switch (two)
                {
                    case "SH": Add("SH"); i++; continue;
                    case "CH": Add("CH"); i++; continue;
                    case "TH": Add("TH"); i++; continue;
                    case "PH": Add("F"); i++; continue;
                    case "NG": Add("NG"); i++; continue;
                    case "CK": Add("K"); i++; continue;
                    case "EE": case "EA": case "IE": Add("IY", true); i++; continue;
                    case "OO": Add("UW", true); i++; continue;
                    case "OU": case "OW": Add("AW", true); i++; continue;
                    case "AI": case "AY": case "EY": Add("EY", true); i++; continue;
                    case "OA": Add("OW", true); i++; continue;
                    case "AR": Add("AA", true); Add("R"); i++; continue;
                    case "ER": case "IR": case "UR": Add("ER", true); i++; continue;
                    case "LL": case "RR": case "SS": case "TT": case "NN": case "MM": case "PP": case "DD": case "BB": case "GG": case "FF": case "ZZ": continue;
                }
                switch (a)
                {
                    case 'A': Add("AE", true); break;
                    case 'E': if (i == w.Length - 1 && sb.Length > 0) break; Add("EH", true); break;
                    case 'I': Add("IH", true); break;
                    case 'O': Add(i == w.Length - 1 ? "OW" : "AA", true); break;
                    case 'U': Add("AH", true); break;
                    case 'Y': if (i == 0) Add("Y"); else Add("IY", true); break;
                    case 'C': Add(b == 'E' || b == 'I' ? "S" : "K"); break;
                    case 'G': Add("G"); break;
                    case 'J': Add("JH"); break;
                    case 'Q': Add("K"); break;
                    case 'X': Add("K"); Add("S"); break;
                    case 'H': Add("HH"); break;
                    default:
                        if (a >= 'A' && a <= 'Z') Add(a.ToString());
                        break;
                }
            }
            if (!stressed) Add("AA", true);
            return sb.ToString().Trim();
        }
    }
}
