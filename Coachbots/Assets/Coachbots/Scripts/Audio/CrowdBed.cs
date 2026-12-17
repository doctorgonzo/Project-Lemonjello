using System;

namespace Coachbots.Audio
{
    /// <summary>
    /// A fight crowd's murmur, as a seamless loop (Punch!, phase 8): many voices' worth of band-passed noise, each band
    /// swelling and fading on its own slow wobble, so it sounds like a hall full of people rather than a hiss. The view
    /// raises its level and brightness with the crowd's excitement. Engine-free and deterministic.
    /// </summary>
    public static class CrowdBed
    {
        public static float[] Make(int rate, float seconds = 6f, int seed = 1)
        {
            int n = Math.Max(rate, (int)(seconds * rate));
            int fade = rate / 2;
            var raw = new float[n + fade];
            var rng = new Rng(seed);
            // Voices: bands between low chatter and shouts, each with its own swell.
            float[] centre = { 320f, 520f, 780f, 1150f, 1700f, 2400f };
            float[] level = { 0.9f, 1f, 0.9f, 0.7f, 0.45f, 0.25f };
            var bands = new Svf[centre.Length];
            var wob = new float[centre.Length];
            var wobRate = new float[centre.Length];
            for (int b = 0; b < centre.Length; b++) { bands[b].Set(centre[b], 1.4f, rate); wob[b] = rng.Unit() * Dsp.TwoPi; wobRate[b] = 0.25f + rng.Unit() * 0.6f; }
            float peak = 0f;
            for (int i = 0; i < raw.Length; i++)
            {
                float t = i / (float)rate, x = 0f;
                for (int b = 0; b < centre.Length; b++)
                {
                    bands[b].Run(rng.Bipolar());
                    float swell = 0.55f + 0.45f * MathF.Sin(wob[b] + Dsp.TwoPi * wobRate[b] * t) * MathF.Sin(wob[b] * 1.7f + Dsp.TwoPi * wobRate[b] * 0.37f * t);
                    x += bands[b].Band * level[b] * swell;
                }
                raw[i] = x;
                peak = Math.Max(peak, Math.Abs(x));
            }
            // Loop it: the tail crossfades into the head, so there's no seam.
            var loop = new float[n];
            float k = peak > 0f ? 0.8f / peak : 0f;
            for (int i = 0; i < n; i++)
            {
                float x = raw[i];
                if (i < fade) { float a = i / (float)fade; x = raw[i] * a + raw[n + i] * (1f - a); }
                loop[i] = Dsp.Soft(x * k);
            }
            return loop;
        }
    }
}
