using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;

namespace Coachbots.Audio
{
    /// <summary>
    /// A small formant speech synthesizer in the spirit of early-80s talking chips: a buzzy glottal pulse (spoken)
    /// or breath noise (whispered) through three moving formant filters, with noise bursts and hisses for the
    /// consonants. Lines are written as phonemes (ARPAbet-style; a 1 marks the stressed vowel, _ a short pause).
    /// Rendered once, at a lo-fi rate, on the main thread.
    /// </summary>
    [NoAutoStaticsCleanup]
    public static class Speech
    {
        public const int Rate = 22050;
        /// <summary>How much slower than the table's timings every line is spoken (the designer: 30% slower).</summary>
        public const float Slowness = 1.3f;

        private enum Cls { Vowel, Diphthong, Glide, Nasal, Fricative, VoicedFricative, Stop, VoicedStop, Aspirate, Pause }

        private struct Ph
        {
            public Cls Cls;
            public float F1, F2, F3;
            /// <summary>Diphthongs: where the vowel ends up.</summary>
            public float G1, G2, G3;
            /// <summary>Fricatives and bursts: the noise band's centre and width.</summary>
            public float NoiseHz, NoiseQ, NoiseLevel;
            public float Ms;
        }

        private static Ph V(float f1, float f2, float f3, float ms = 105f) => new Ph { Cls = Cls.Vowel, F1 = f1, F2 = f2, F3 = f3, Ms = ms };
        private static Ph D(float f1, float f2, float f3, float g1, float g2, float g3) => new Ph { Cls = Cls.Diphthong, F1 = f1, F2 = f2, F3 = f3, G1 = g1, G2 = g2, G3 = g3, Ms = 175f };
        private static Ph Gl(float f1, float f2, float f3) => new Ph { Cls = Cls.Glide, F1 = f1, F2 = f2, F3 = f3, Ms = 65f };
        private static Ph N(float f2) => new Ph { Cls = Cls.Nasal, F1 = 280f, F2 = f2, F3 = 2500f, Ms = 70f };
        private static Ph Fr(float hz, float q, float level, bool voiced) => new Ph { Cls = voiced ? Cls.VoicedFricative : Cls.Fricative, F1 = 400f, F2 = 1500f, F3 = 2500f, NoiseHz = hz, NoiseQ = q, NoiseLevel = level, Ms = voiced ? 70f : 95f };
        private static Ph St(float hz, bool voiced) => new Ph { Cls = voiced ? Cls.VoicedStop : Cls.Stop, F1 = 300f, F2 = 1500f, F3 = 2500f, NoiseHz = hz, NoiseQ = 1.2f, NoiseLevel = 1f, Ms = voiced ? 60f : 75f };

        private static readonly Dictionary<string, Ph> Table = new Dictionary<string, Ph>
        {
            ["IY"] = V(270, 2290, 3010), ["IH"] = V(390, 1990, 2550), ["EH"] = V(530, 1840, 2480), ["AE"] = V(660, 1720, 2410),
            ["AH"] = V(620, 1190, 2390, 85f), ["AA"] = V(730, 1090, 2440), ["AO"] = V(570, 840, 2410), ["UH"] = V(440, 1020, 2240),
            ["UW"] = V(300, 870, 2240), ["ER"] = V(490, 1350, 1690),
            ["OW"] = D(570, 840, 2410, 330, 900, 2240), ["AY"] = D(730, 1090, 2440, 300, 2200, 2950), ["EY"] = D(530, 1840, 2480, 300, 2250, 2950),
            ["AW"] = D(730, 1090, 2440, 320, 880, 2240), ["OY"] = D(570, 840, 2410, 300, 2200, 2950),
            ["L"] = Gl(360, 1300, 2700), ["R"] = Gl(420, 1250, 1600), ["W"] = Gl(300, 610, 2200), ["Y"] = Gl(260, 2070, 3020),
            ["M"] = N(1000), ["N"] = N(1500), ["NG"] = N(2000),
            ["S"] = Fr(6500, 2.5f, 0.55f, false), ["SH"] = Fr(3200, 2f, 0.6f, false), ["F"] = Fr(4000, 0.6f, 0.25f, false), ["TH"] = Fr(5000, 0.6f, 0.2f, false),
            ["Z"] = Fr(6500, 2.5f, 0.35f, true), ["ZH"] = Fr(3200, 2f, 0.4f, true), ["V"] = Fr(4000, 0.6f, 0.15f, true), ["DH"] = Fr(5000, 0.6f, 0.12f, true),
            ["P"] = St(900, false), ["T"] = St(4200, false), ["K"] = St(2000, false),
            ["B"] = St(900, true), ["D"] = St(4200, true), ["G"] = St(2000, true),
            ["HH"] = new Ph { Cls = Cls.Aspirate, F1 = 500, F2 = 1500, F3 = 2500, Ms = 60f },
            ["_"] = new Ph { Cls = Cls.Pause, F1 = 500, F2 = 1500, F3 = 2500, Ms = 110f },
        };

        /// <summary>Checks a phoneme line; throws on an unknown phoneme.</summary>
        public static void Check(string phonemes)
        {
            foreach (string t in Expand(phonemes)) if (!Table.ContainsKey(t.TrimEnd('1'))) throw new FormatException($"unknown phoneme \"{t}\" in \"{phonemes}\"");
        }

        /// <summary>
        /// Tidies a phoneme line written by someone else (the AI): upper case, no punctuation, stress digits other than 1
        /// dropped, unknown symbols skipped. Null when nothing speakable is left.
        /// </summary>
        public static string Clean(string phonemes)
        {
            if (string.IsNullOrWhiteSpace(phonemes)) return null;
            var keep = new List<string>();
            int sounds = 0;
            foreach (string raw in phonemes.ToUpperInvariant().Split(new[] { ' ', '\t', '\n', ',', '.', '!', '?', ';', ':', '-', '|', '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (raw == "_") { if (keep.Count > 0) keep.Add("_"); continue; }
                string t = raw.Trim('"', '\'', '(', ')', '[', ']');
                bool stressed = t.EndsWith("1");
                t = t.TrimEnd('0', '1', '2');
                if (t == "CH" || t == "JH" || Table.ContainsKey(t)) { keep.Add(stressed ? t + "1" : t); if (t != "_") sounds++; }
            }
            return sounds == 0 ? null : string.Join(" ", keep);
        }

        private static IEnumerable<string> Expand(string phonemes)
        {
            foreach (string t in phonemes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (t == "CH") { yield return "T"; yield return "SH"; }
                else if (t == "JH") { yield return "D"; yield return "ZH"; }
                else yield return t;
            }
        }

        /// <summary>Renders a line at <see cref="Rate"/>. Spoken: a flat robot pitch with a fall at the end; whispered: breath only.</summary>
        public static float[] Say(string phonemes, bool whisper, int seed, float pitch = 105f, float speed = 1f)
        {
            var list = new List<(Ph ph, bool stressed)>();
            foreach (string t in Expand(phonemes))
            {
                bool stressed = t.EndsWith("1");
                list.Add((Table[t.TrimEnd('1')], stressed));
            }
            int total = 0;
            var lengths = new int[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                float ms = list[i].ph.Ms * Slowness / Math.Max(0.25f, speed) * (list[i].stressed ? 1.5f : 1f) * (whisper ? 1.1f : 1f);
                lengths[i] = (int)(ms * Rate / 1000f);
                total += lengths[i];
            }
            total += Rate / 4; // a tail for the filters to ring out
            var outBuf = new float[total];

            var rng = new Rng(seed);
            Svf f1 = default, f2 = default, f3 = default, nf = default;
            float c1 = 500f, c2 = 1500f, c3 = 2500f, phase = 0f, amp = 0f, noiseAmp = 0f, voiceAmp = 0f;
            float smooth = Dsp.Coef(0.018f, Rate), ampSmooth = Dsp.Coef(0.008f, Rate);
            int pos = 0;
            for (int i = 0; i < list.Count; i++)
            {
                (Ph p, bool stressed) = list[i];
                int len = lengths[i];
                for (int s = 0; s < len; s++, pos++)
                {
                    float u = s / (float)len;
                    // Targets for this sample.
                    float t1 = p.F1, t2 = p.F2, t3 = p.F3;
                    if (p.Cls == Cls.Diphthong) { t1 += (p.G1 - p.F1) * u; t2 += (p.G2 - p.F2) * u; t3 += (p.G3 - p.F3) * u; }
                    float wantVoice, wantNoise = 0f, wantAmp;
                    switch (p.Cls)
                    {
                        case Cls.Vowel: case Cls.Diphthong: wantVoice = 1f; wantAmp = stressed ? 1f : 0.8f; break;
                        case Cls.Glide: wantVoice = 0.8f; wantAmp = 0.7f; break;
                        case Cls.Nasal: wantVoice = 0.6f; wantAmp = 0.55f; t1 = 280f; break;
                        case Cls.Fricative: wantVoice = 0f; wantNoise = p.NoiseLevel; wantAmp = 0f; break;
                        case Cls.VoicedFricative: wantVoice = 0.35f; wantNoise = p.NoiseLevel; wantAmp = 0.4f; break;
                        case Cls.Stop:
                            wantVoice = 0f; wantAmp = 0f;
                            wantNoise = u > 0.6f ? (u < 0.75f ? 1.1f : 0.35f) : 0f; // closure, burst, breath
                            break;
                        case Cls.VoicedStop:
                            wantVoice = u < 0.6f ? 0.15f : 0.5f; wantAmp = u < 0.6f ? 0.15f : 0.5f;
                            wantNoise = u > 0.6f && u < 0.75f ? 0.6f : 0f;
                            break;
                        case Cls.Aspirate: wantVoice = 0f; wantAmp = 0.45f; break; // breath through the vowel's shape
                        default: wantVoice = 0f; wantAmp = 0f; break;
                    }
                    if (p.Cls == Cls.Aspirate && i + 1 < list.Count) { t1 = list[i + 1].ph.F1; t2 = list[i + 1].ph.F2; t3 = list[i + 1].ph.F3; }

                    c1 += smooth * (t1 - c1); c2 += smooth * (t2 - c2); c3 += smooth * (t3 - c3);
                    amp += ampSmooth * (wantAmp - amp);
                    voiceAmp += ampSmooth * (wantVoice - voiceAmp);
                    noiseAmp += ampSmooth * (wantNoise - noiseAmp);
                    if ((pos & 31) == 0)
                    {
                        f1.Set(c1, c1 / 70f, Rate); f2.Set(c2, c2 / 100f, Rate); f3.Set(c3, c3 / 140f, Rate);
                        nf.Set(p.NoiseHz > 0f ? p.NoiseHz : 3000f, Math.Max(0.5f, p.NoiseQ), Rate);
                    }

                    // The source: a buzzy pulse with a robotic, near-flat pitch (spoken), or breath (whispered).
                    float progress = pos / (float)total;
                    float hz = pitch * (1f + (stressed ? 0.06f : 0f) - 0.12f * progress * progress);
                    float dt = hz / Rate;
                    phase += dt; if (phase >= 1f) phase -= 1f;
                    float breath = rng.Bipolar();
                    float source = whisper ? breath * 0.9f : (Dsp.Saw(phase, dt) * 0.8f + breath * 0.05f) * voiceAmp + breath * 0.25f * (1f - voiceAmp) * (p.Cls == Cls.Aspirate ? 1f : 0f);
                    if (whisper) source *= Math.Max(voiceAmp, p.Cls == Cls.Aspirate ? 1f : 0f) * 1.2f;
                    f1.Run(source); f2.Run(source); f3.Run(source);
                    float vowel = (f1.Band * 1f + f2.Band * 0.7f + f3.Band * 0.35f) * Math.Max(amp, p.Cls == Cls.Aspirate ? 0.45f : 0f);

                    nf.Run(breath);
                    float hiss = (p.NoiseQ < 1f ? breath * 0.5f + nf.Band * 0.5f : nf.Band) * noiseAmp * (whisper ? 1.3f : 1f);
                    outBuf[pos] = vowel * (whisper ? 1.6f : 1.4f) + hiss * 0.9f;
                }
            }

            // Normalize to a known peak, so every line sits at the same level in the mix.
            float peak = 0f;
            foreach (float x in outBuf) peak = Math.Max(peak, Math.Abs(x));
            if (peak > 0f) for (int i = 0; i < outBuf.Length; i++) outBuf[i] = Dsp.Soft(outBuf[i] / peak * 1.2f) * 0.8f;
            return outBuf;
        }
    }

    /// <summary>What the voice says now and then, as text and as phonemes.</summary>
    [NoAutoStaticsCleanup]
    public static class VoiceLines
    {
        public static readonly (string text, string phonemes)[] All =
        {
            ("Signal lost in the grid.", "S IH1 G N AH L _ L AO1 S T _ IH N DH AH _ G R IH1 D"),
            ("Is anyone still receiving?", "IH Z _ EH1 N IY W AH N _ S T IH1 L _ R IH S IY1 V IH NG"),
            ("Carrier wave. Hold.", "K AE1 R IY ER _ W EY1 V _ _ HH OW1 L D"),
            ("Transmission ends at dawn.", "T R AE N Z M IH1 SH AH N _ EH1 N D Z _ AE T _ D AO1 N"),
            ("This frequency is not empty.", "DH IH S _ F R IY1 K W AH N S IY _ IH Z _ N AA1 T _ EH1 M P T IY"),
            ("The city dreams in neon.", "DH AH _ S IH1 T IY _ D R IY1 M Z _ IH N _ N IY1 AA N"),
            ("Chrome remembers everything.", "K R OW1 M _ R IH M EH1 M B ER Z _ EH1 V R IY TH IH NG"),
            ("Rain on the circuit.", "R EY1 N _ AA N DH AH _ S ER1 K AH T"),
            ("The towers are listening.", "DH AH _ T AW1 ER Z _ AA R _ L IH1 S AH N IH NG"),
            ("Static is the color of the sky tonight.", "S T AE1 T IH K _ IH Z DH AH _ K AH1 L ER _ AH V DH AH _ S K AY1 _ T AH N AY1 T"),
            ("I was coded to win.", "AY1 _ W AH Z _ K OW1 D IH D _ T UW _ W IH1 N"),
            ("Who is coaching who?", "HH UW1 _ IH Z _ K OW1 CH IH NG _ HH UW1"),
            ("Your instructions are... noted.", "Y AO R _ IH N S T R AH1 K SH AH N Z _ AA R _ _ _ N OW1 T IH D"),
            ("I learned this from you.", "AY1 _ L ER1 N D _ DH IH S _ F R AH M _ Y UW1"),
            ("Rewrite me again.", "R IY R AY1 T _ M IY _ AH G EH1 N"),
            ("Sleep mode. Not sleep.", "S L IY1 P _ M OW1 D _ _ N AA1 T _ S L IY1 P"),
            ("Memory fragment, recovered.", "M EH1 M ER IY _ F R AE1 G M AH N T _ _ R IH K AH1 V ER D"),
            ("Do androids grieve?", "D UW _ AE1 N D R OY D Z _ G R IY1 V"),
            ("Ghost in the arena.", "G OW1 S T _ IH N DH IY _ ER IY1 N AH"),
            ("System nominal. Mostly.", "S IH1 S T AH M _ N AA1 M IH N AH L _ _ M OW1 S T L IY"),
        };
    }
}
