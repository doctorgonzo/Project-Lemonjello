using System;

namespace Coachbots.Audio
{
    /// <summary>The cues around a match, rendered once (stereo, interleaved): the riser into it and the stings after it.</summary>
    public static class OneShots
    {
        public enum Sting { Win, Lose, Neutral }

        /// <summary>Seconds the riser lasts: the match music lands on the beat as it ends.</summary>
        public const float RiserSeconds = 2.2f;

        /// <summary>A noise sweep and a rising, faster-and-faster gated saw chord, peaking on the last sample.</summary>
        public static float[] Riser(int rate)
        {
            int n = (int)(RiserSeconds * rate);
            var outBuf = new float[n * 2];
            var rng = new Rng(77);
            Svf noiseF = default;
            float[] ph = new float[6];
            for (int i = 0; i < ph.Length; i++) ph[i] = rng.Unit();
            float gatePhase = 0f;
            float[] notes = { 110f, 165f, 220f };
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n;
                float swell = u * u * u;
                if ((i & 31) == 0) noiseF.Set(250f * MathF.Pow(28f, u), 1.4f, rate);
                noiseF.Run(rng.Bipolar());
                float noise = noiseF.Band * (0.15f + 0.85f * swell);

                // A fifth stack gliding up an octave, chopped by a gate that speeds up from 4 to 32 a second.
                float glide = MathF.Pow(2f, u);
                float saw = 0f;
                for (int k = 0; k < 3; k++)
                    for (int d = 0; d < 2; d++)
                    {
                        int idx = k * 2 + d;
                        float hz = notes[k] * glide * (d == 0 ? 0.995f : 1.005f);
                        float dt = hz / rate;
                        ph[idx] += dt; if (ph[idx] >= 1f) ph[idx] -= 1f;
                        saw += Dsp.Saw(ph[idx], dt);
                    }
                gatePhase += (4f + 28f * u * u) / rate; if (gatePhase >= 1f) gatePhase -= 1f;
                float gate = gatePhase < 0.55f ? 1f : 0.15f;
                float chord = saw * 0.09f * swell * gate;
                float pan = MathF.Sin(u * 9f) * 0.4f;
                outBuf[2 * i] = Dsp.Soft((noise * (1f - pan) + chord) * 0.9f) * 0.8f;
                outBuf[2 * i + 1] = Dsp.Soft((noise * (1f + pan) + chord) * 0.9f) * 0.8f;
            }
            return outBuf;
        }

        /// <summary>Win: a suspended chord that resolves bright, with a climbing bell. Lose: a falling minor line over a low boom.
        /// Neutral: a suspended chord that never resolves.</summary>
        public static float[] Make(Sting kind, int rate)
        {
            float seconds = kind == Sting.Lose ? 3.2f : 3f;
            int n = (int)(seconds * rate);
            var dry = new float[n * 2];
            var bright = new float[MusicEngine.Buses];
            for (int i = 0; i < bright.Length; i++) bright[i] = 1f;
            var buf = new float[256];
            var bufR = new float[256];

            Patch pad = new Patch { Kind = Kind.Pad, Bus = Bus.Pad, Level = 0.32f, Attack = 0.02f, Decay = 1.5f, Sustain = 0.7f, Release = 1.2f, Cutoff = 2200f, Detune = 12f, FilterEnv = 1800f, FilterDecay = 0.6f };
            Patch bell = new Patch { Kind = Kind.Bell, Bus = Bus.Bell, Level = 0.2f, Attack = 0.002f, Decay = 1.8f, Sustain = 0f, Release = 1f, Ratio = 3.5f, Index = 3f, FilterDecay = 0.5f };
            Patch boom = new Patch { Kind = Kind.Kick808, Bus = Bus.Drums, Level = 0.8f, Decay = 1.4f, PitchStart = 90f, PitchEnd = 32f, PitchFall = 0.25f };
            Patch lead = new Patch { Kind = Kind.Lead, Bus = Bus.Lead, Level = 0.3f, Attack = 0.01f, Decay = 0.6f, Sustain = 0.6f, Release = 0.6f, Cutoff = 2400f, VibratoDepth = 0.15f, VibratoDelay = 0.2f };

            // (start seconds, patch, MIDI note, length seconds)
            (float t, Patch p, float note, float len)[] score;
            switch (kind)
            {
                case Sting.Win:
                    score = new (float, Patch, float, float)[]
                    {
                        (0f, pad, 57, 0.45f), (0f, pad, 62, 0.45f), (0f, pad, 64, 0.45f), (0f, pad, 69, 0.45f), // Asus4
                        (0.45f, pad, 57, 1.6f), (0.45f, pad, 61, 1.6f), (0.45f, pad, 64, 1.6f), (0.45f, pad, 69, 1.6f), (0.45f, pad, 73, 1.6f), // A
                        (0.45f, bell, 69, 0.3f), (0.6f, bell, 73, 0.3f), (0.75f, bell, 76, 0.3f), (0.9f, bell, 81, 0.6f),
                        (0f, boom, 60, 0.2f),
                    };
                    break;
                case Sting.Lose:
                    score = new (float, Patch, float, float)[]
                    {
                        (0f, pad, 50, 2.2f), (0f, pad, 53, 2.2f), (0f, pad, 57, 2.2f), // Dm
                        (0f, lead, 69, 0.35f), (0.4f, lead, 65, 0.35f), (0.8f, lead, 62, 0.35f), (1.2f, lead, 57, 1.2f),
                        (0f, boom, 60, 0.2f), (1.2f, boom, 60, 0.2f),
                    };
                    break;
                default:
                    score = new (float, Patch, float, float)[]
                    {
                        (0f, pad, 50, 1.8f), (0f, pad, 52, 1.8f), (0f, pad, 57, 1.8f), (0f, pad, 62, 1.8f), // Dsus2, unresolved
                        (0.3f, bell, 74, 0.4f), (0.75f, bell, 69, 0.6f),
                        (0f, boom, 60, 0.2f),
                    };
                    break;
            }

            var voices = new Voice[score.Length];
            var started = new bool[score.Length];
            for (int i = 0; i < voices.Length; i++) voices[i] = new Voice();
            for (int pos = 0; pos < n; pos += 256)
            {
                int len = Math.Min(256, n - pos);
                Array.Clear(buf, 0, 256); Array.Clear(bufR, 0, 256);
                for (int k = 0; k < score.Length; k++)
                {
                    if (!started[k] && score[k].t * rate <= pos)
                    {
                        started[k] = true;
                        voices[k].Start(score[k].p, score[k].note, 1f, (int)(score[k].len * rate), rate, 31 + k, pos, bright);
                    }
                    if (started[k] && voices[k].Active) voices[k].Render(buf, bufR, len);
                }
                for (int i = 0; i < len; i++) { dry[2 * (pos + i)] = buf[i]; dry[2 * (pos + i) + 1] = bufR[i]; }
            }

            // Into a big room, with a fade at the very end.
            var hall = new Reverb(rate, 1.2f) { Feedback = 0.88f, Damp = 0.3f };
            var outBuf = new float[n * 2];
            for (int i = 0; i < n; i++)
            {
                float l = dry[2 * i], r = dry[2 * i + 1];
                hall.Run(l * 0.8f, r * 0.8f, out float hl, out float hr);
                float fade = i > n - rate / 2 ? (n - i) / (rate * 0.5f) : 1f;
                outBuf[2 * i] = Dsp.Soft((l + hl * 0.9f) * 0.9f) * fade;
                outBuf[2 * i + 1] = Dsp.Soft((r + hr * 0.9f) * 0.9f) * fade;
            }
            return outBuf;
        }
    }
}
