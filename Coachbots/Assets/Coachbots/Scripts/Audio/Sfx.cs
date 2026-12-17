using System;

namespace Coachbots.Audio
{
    /// <summary>Every sound effect: the menus' blips, then the match's.</summary>
    public enum SfxId
    {
        // Menus: subtle beeps, bloops and blips.
        Focus, Confirm, Back, Type, Error,
        // The match: guns, hits and damage.
        MainGun, MachineGun, Hit, Ricochet, PartBroken, RobotOut, Bump, CoverHit, CoverBroken,
        // Tactics.
        MineDropped, MineBlast, Ability, DroneCalled, DroneFired, DroneDown, EnergyMode,
        // The field.
        Pickup, Repair, ZoneAppeared, ZoneMoved, SittingDuck,
        // SALVO: the artillery, the clock, the radio, the shop.
        Launch, BlastSmall, BlastBig, BlastHuge, Thud, Split, ClockTick, Buzzer, Radio, Cash,
        // Punch!: the bell and the leather.
        Bell, PunchHead, PunchBody, PunchBlock,
    }

    /// <summary>
    /// The sound effects, synthesized once (mono, at the engine's rate): quiet, digital, 80s-computer sounds that sit
    /// under the music. First drafts, for the MUSIC TEST screen.
    /// </summary>
    public static class SfxBank
    {
        public static int Count => Enum.GetValues(typeof(SfxId)).Length;

        /// <summary>Each sound's level in the mix (menu blips are the softest).</summary>
        public static float Level(SfxId id)
        {
            switch (id)
            {
                case SfxId.Focus: return 0.12f;
                case SfxId.Type: return 0.1f;
                case SfxId.Confirm: return 0.22f;
                case SfxId.Back: return 0.2f;
                case SfxId.Error: return 0.22f;
                case SfxId.MachineGun: return 0.18f;
                case SfxId.DroneFired: return 0.14f;
                case SfxId.Hit: case SfxId.CoverHit: return 0.22f;
                case SfxId.RobotOut: case SfxId.MineBlast: return 0.5f;
                case SfxId.PartBroken: return 0.4f;
                case SfxId.BlastHuge: return 0.6f;
                case SfxId.BlastBig: return 0.45f;
                case SfxId.BlastSmall: return 0.35f;
                case SfxId.Launch: return 0.28f;
                case SfxId.ClockTick: return 0.2f;
                case SfxId.Bell: return 0.5f;
                case SfxId.PunchHead: case SfxId.PunchBody: return 0.4f;
                case SfxId.PunchBlock: return 0.25f;
                case SfxId.Radio: return 0.22f;
                default: return 0.3f;
            }
        }

        public static float[][] RenderAll(int rate)
        {
            var all = new float[Count][];
            for (int i = 0; i < all.Length; i++) all[i] = Render((SfxId)i, rate);
            return all;
        }

        public static float[] Render(SfxId id, int rate)
        {
            var rng = new Rng(100 + (int)id);
            float Sine(float hz, float t) => MathF.Sin(Dsp.TwoPi * hz * t);
            Svf bp = default;

            switch (id)
            {
                case SfxId.Focus:
                    return Make(rate, 0.03f, (t, i) => Sine(2200f, t) * Env(t, 0.001f, 0.007f));
                case SfxId.Type:
                    return Make(rate, 0.015f, (t, i) => Sine(3000f, t) * Env(t, 0.0005f, 0.003f));
                case SfxId.Confirm:
                    return Make(rate, 0.12f, (t, i) => Sine(t < 0.045f ? 1320f : 1760f, t) * Env(t, 0.002f, 0.04f) * (t < 0.045f ? 1f : 1.15f));
                case SfxId.Back:
                    return Make(rate, 0.14f, (t, i) => Sine(880f * MathF.Pow(0.66f, t / 0.1f), t) * Env(t, 0.003f, 0.05f));
                case SfxId.Error:
                    return Make(rate, 0.3f, (t, i) =>
                    {
                        float hz = t < 0.11f ? 494f : 392f;
                        float tt = t < 0.11f ? t : t - 0.12f;
                        if (t >= 0.11f && t < 0.12f) return 0f;
                        float tone = Sine(hz, t) * 0.8f + Sine(hz * 2f, t) * 0.15f;
                        return tone * Env(tt, 0.004f, 0.06f);
                    });

                case SfxId.MainGun:
                {
                    float ph = 0f;
                    return Make(rate, 0.25f, (t, i) =>
                    {
                        ph += (55f + 140f * MathF.Exp(-t / 0.03f)) / rate;
                        if ((i & 31) == 0) bp.Set(1800f * MathF.Exp(-t / 0.05f) + 300f, 0.9f, rate);
                        bp.Run(rng.Bipolar());
                        return Dsp.Soft(MathF.Sin(Dsp.TwoPi * ph) * 1.3f) * Env(t, 0.001f, 0.06f) + bp.Band * Env(t, 0.0005f, 0.02f) * 1.2f;
                    });
                }
                case SfxId.MachineGun:
                    return Make(rate, 0.05f, (t, i) =>
                    {
                        if (i == 0) bp.Set(2600f, 1.2f, rate);
                        bp.Run(rng.Bipolar());
                        return bp.Band * Env(t, 0.0005f, 0.01f) * 1.4f + Dsp.Pulse((900f * t) % 1f, 900f / rate, 0.5f) * Env(t, 0.0005f, 0.006f) * 0.3f;
                    });
                case SfxId.Hit:
                    return Make(rate, 0.09f, (t, i) =>
                    {
                        if (i == 0) bp.Set(2500f, 2f, rate);
                        bp.Run(rng.Bipolar());
                        return bp.Band * Env(t, 0.0005f, 0.015f) * 1.3f + Sine(1240f, t) * Env(t, 0.001f, 0.02f) * 0.4f;
                    });
                case SfxId.Ricochet:
                {
                    float ph = 0f;
                    return Make(rate, 0.15f, (t, i) => { ph += 3000f * MathF.Pow(0.4f, t / 0.12f) / rate; return MathF.Sin(Dsp.TwoPi * ph) * Env(t, 0.002f, 0.05f) * 0.7f; });
                }
                case SfxId.PartBroken:
                    return Make(rate, 0.4f, (t, i) =>
                    {
                        // Bit-crushed noise and a low fall: something digital breaking.
                        float n = (int)(rng.Bipolar() * 4f) / 4f;
                        float hold = (i / 6) % 2 == 0 ? n : -n;
                        return hold * Env(t, 0.001f, 0.08f) * 0.6f + Sine(120f * MathF.Pow(0.5f, t / 0.3f), t) * Env(t, 0.002f, 0.12f) * 0.7f;
                    });
                case SfxId.RobotOut:
                {
                    float ph = 0f;
                    return Make(rate, 0.8f, (t, i) =>
                    {
                        ph += 600f * MathF.Pow(0.08f, t / 0.7f) / rate;
                        if ((i & 31) == 0) bp.Set(900f * MathF.Exp(-t / 0.3f) + 120f, 0.7f, rate);
                        bp.Run(rng.Bipolar());
                        float crush = (int)(Dsp.Saw(ph % 1f, 0.01f) * 3f) / 3f;
                        return bp.Band * Env(t, 0.001f, 0.25f) * 1.4f + crush * Env(t, 0.005f, 0.2f) * 0.35f;
                    });
                }
                case SfxId.Bump:
                    return Make(rate, 0.12f, (t, i) => Sine(90f * MathF.Pow(0.6f, t / 0.1f), t) * Env(t, 0.002f, 0.04f));
                case SfxId.CoverHit:
                    return Make(rate, 0.08f, (t, i) =>
                    {
                        if (i == 0) bp.Set(700f, 1.5f, rate);
                        bp.Run(rng.Bipolar());
                        return bp.Band * Env(t, 0.0005f, 0.015f) * 1.6f;
                    });
                case SfxId.CoverBroken:
                    return Make(rate, 0.3f, (t, i) =>
                    {
                        if ((i & 31) == 0) bp.Set(500f + 400f * MathF.Sin(t * 60f), 1f, rate);
                        bp.Run(rng.Bipolar());
                        return bp.Band * Env(t, 0.002f, 0.08f) * 1.6f;
                    });

                case SfxId.MineDropped:
                    return Make(rate, 0.12f, (t, i) => Sine(t < 0.04f ? 330f : 247f, t) * Env(t, 0.002f, 0.03f));
                case SfxId.MineBlast:
                    return Make(rate, 0.5f, (t, i) =>
                    {
                        if ((i & 31) == 0) bp.Set(1200f * MathF.Exp(-t / 0.12f) + 150f, 0.8f, rate);
                        bp.Run(rng.Bipolar());
                        return bp.Band * Env(t, 0.001f, 0.12f) * 1.5f + Sine(60f, t) * Env(t, 0.001f, 0.15f) * 0.8f;
                    });
                case SfxId.Ability:
                {
                    float ph = 0f;
                    return Make(rate, 0.35f, (t, i) =>
                    {
                        ph += (300f * MathF.Pow(5f, t / 0.3f)) / rate;
                        float shimmer = MathF.Sin(Dsp.TwoPi * ph) + 0.4f * MathF.Sin(Dsp.TwoPi * ph * 1.5f);
                        return shimmer * Env(t, 0.05f, 0.1f) * 0.5f;
                    });
                }
                case SfxId.DroneCalled:
                    return Make(rate, 0.25f, (t, i) => { int n = Math.Min(2, (int)(t / 0.06f)); float hz = n == 0 ? 880f : n == 1 ? 1109f : 1319f; return Dsp.Pulse((hz * t) % 1f, hz / rate, 0.3f) * Env(t - n * 0.06f, 0.002f, 0.04f) * 0.35f; });
                case SfxId.DroneFired:
                    return Make(rate, 0.05f, (t, i) => Sine(1800f * MathF.Pow(0.5f, t / 0.04f), t) * Env(t, 0.001f, 0.012f));
                case SfxId.DroneDown:
                {
                    float ph = 0f;
                    return Make(rate, 0.3f, (t, i) => { ph += 1500f * MathF.Pow(0.2f, t / 0.25f) / rate; return Dsp.Pulse(ph % 1f, 0.02f, 0.5f) * Env(t, 0.002f, 0.08f) * 0.35f; });
                }
                case SfxId.EnergyMode:
                    return Make(rate, 0.1f, (t, i) => Sine(t < 0.035f ? 1047f : 1568f, t) * Env(t < 0.035f ? t : t - 0.035f, 0.001f, 0.02f) * 0.8f);

                case SfxId.Pickup:
                    return Make(rate, 0.2f, (t, i) => (Sine(t < 0.06f ? 1568f : 2093f, t) + 0.3f * Sine(t < 0.06f ? 3136f : 4186f, t)) * Env(t < 0.06f ? t : t - 0.06f, 0.002f, 0.05f) * 0.7f);
                case SfxId.Repair:
                    return Make(rate, 0.3f, (t, i) => Sine(660f * MathF.Pow(1.5f, t / 0.25f), t) * Env(t, 0.03f, 0.1f) * 0.6f);
                case SfxId.ZoneAppeared:
                    return Make(rate, 0.9f, (t, i) =>
                    {
                        int n = Math.Min(2, (int)(t / 0.14f));
                        float hz = n == 0 ? 659f : n == 1 ? 784f : 988f;
                        float tt = t - n * 0.14f;
                        return (Sine(hz, t) + 0.25f * Sine(hz * 3f, t)) * Env(tt, 0.003f, n == 2 ? 0.25f : 0.08f) * 0.5f;
                    });
                case SfxId.ZoneMoved:
                    return Make(rate, 0.4f, (t, i) => (Sine(784f, t) + 0.25f * Sine(2352f, t)) * Env(t, 0.003f, 0.1f) * 0.45f);
                case SfxId.SittingDuck:
                    return Make(rate, 0.25f, (t, i) => (t % 0.12f < 0.05f ? 1f : 0f) * Dsp.Pulse((1200f * t) % 1f, 1200f / rate, 0.5f) * 0.25f * (t < 0.24f ? 1f : 0f));

                // ---------------------------------------------------- SALVO
                case SfxId.Launch:
                {
                    // A deep thump with a bright digital crack, then a falling whoosh.
                    float ph = 0f;
                    return Make(rate, 0.35f, (t, i) =>
                    {
                        ph += (45f + 130f * MathF.Exp(-t / 0.05f)) / rate;
                        if ((i & 31) == 0) bp.Set(2400f * MathF.Exp(-t / 0.12f) + 400f, 0.8f, rate);
                        bp.Run(rng.Bipolar());
                        return MathF.Sin(Dsp.TwoPi * ph) * Env(t, 0.002f, 0.08f) + bp.Band * Env(t, 0.001f, 0.06f) * 0.9f;
                    });
                }
                case SfxId.BlastSmall: return Blast(rate, rng, 0.5f, 0.12f, 900f, 70f, 4);
                case SfxId.BlastBig: return Blast(rate, rng, 0.9f, 0.22f, 700f, 52f, 3);
                case SfxId.BlastHuge: return Blast(rate, rng, 1f, 0.45f, 500f, 38f, 2);
                case SfxId.Thud:
                    return Make(rate, 0.25f, (t, i) =>
                    {
                        if ((i & 31) == 0) bp.Set(300f, 0.8f, rate);
                        bp.Run(rng.Bipolar());
                        return bp.Band * Env(t, 0.002f, 0.06f) * 1.6f + Sine(65f, t) * Env(t, 0.002f, 0.07f) * 0.8f;
                    });
                case SfxId.Split:
                {
                    float ph = 0f;
                    return Make(rate, 0.14f, (t, i) => { ph += 900f * MathF.Pow(2.2f, t / 0.12f) / rate; return Dsp.Pulse(ph % 1f, 0.03f, 0.3f) * Env(t, 0.001f, 0.035f); });
                }
                case SfxId.ClockTick:
                    return Make(rate, 0.05f, (t, i) => (Sine(1760f, t) + 0.3f * Sine(3520f, t)) * Env(t, 0.0005f, 0.01f));
                case SfxId.Buzzer:
                    // Time's up: a low, filtered square, two pulses.
                    return Make(rate, 0.45f, (t, i) =>
                    {
                        if (i == 0) bp.Set(700f, 1.4f, rate);
                        bp.Run(Dsp.Pulse((110f * t) % 1f, 110f / rate, 0.5f));
                        float gate = t < 0.18f || (t > 0.22f && t < 0.42f) ? 1f : 0f;
                        return bp.Low * gate;
                    });
                case SfxId.Radio:
                    // A gunner answers: a squelch of noise, then a two-note chirp.
                    return Make(rate, 0.22f, (t, i) =>
                    {
                        if (i == 0) bp.Set(1800f, 2.5f, rate);
                        bp.Run(rng.Bipolar());
                        float chirp = t > 0.05f ? Sine(t < 0.11f ? 1319f : 1760f, t) * Env(t - 0.05f, 0.002f, 0.06f) : 0f;
                        return bp.Band * Env(t, 0.001f, 0.025f) * 1.2f + chirp * 0.7f;
                    });
                case SfxId.Bell:
                {
                    // The ring bell: a bright strike, then inharmonic partials ringing out, with a little beat.
                    float[] hz = { 830f, 1988f, 2763f, 3570f, 837f };
                    float[] amp = { 1f, 0.55f, 0.35f, 0.2f, 0.6f };
                    float[] decay = { 0.55f, 0.32f, 0.2f, 0.12f, 0.5f };
                    return Make(rate, 1f, (t, i) =>
                    {
                        float x = 0f;
                        for (int k = 0; k < hz.Length; k++) x += Sine(hz[k], t) * amp[k] * Env(t, 0.001f, decay[k]);
                        if (i == 0) bp.Set(4200f, 2f, rate);
                        bp.Run(rng.Bipolar());
                        return x * 0.32f + bp.Band * Env(t, 0.0005f, 0.006f) * 0.8f;
                    });
                }
                case SfxId.PunchHead:
                    // Leather on a face: a slap of bright noise over a short low knock.
                    return Make(rate, 0.16f, (t, i) =>
                    {
                        if (i == 0) bp.Set(1600f, 1.3f, rate);
                        bp.Run(rng.Bipolar());
                        return bp.Band * Env(t, 0.0008f, 0.018f) * 1.8f + Sine(110f * MathF.Exp(-t / 0.05f) + 60f, t) * Env(t, 0.001f, 0.04f) * 0.9f;
                    });
                case SfxId.PunchBody:
                    // Into the ribs: deeper and duller, more thump than slap.
                    return Make(rate, 0.22f, (t, i) =>
                    {
                        if ((i & 31) == 0) bp.Set(500f, 0.9f, rate);
                        bp.Run(rng.Bipolar());
                        return bp.Band * Env(t, 0.002f, 0.035f) * 1.7f + Sine(70f, t) * Env(t, 0.002f, 0.07f) * 0.95f;
                    });
                case SfxId.PunchBlock:
                    // Glove on glove: a soft, padded tap.
                    return Make(rate, 0.1f, (t, i) =>
                    {
                        if (i == 0) bp.Set(900f, 1.6f, rate);
                        bp.Run(rng.Bipolar());
                        return bp.Band * Env(t, 0.001f, 0.012f) * 1.6f + Sine(180f, t) * Env(t, 0.001f, 0.02f) * 0.5f;
                    });
                case SfxId.Cash:
                    return Make(rate, 0.25f, (t, i) =>
                    {
                        int n = Math.Min(2, (int)(t / 0.05f));
                        float hz = n == 0 ? 1568f : n == 1 ? 1976f : 2349f;
                        return Dsp.Pulse((hz * t) % 1f, hz / rate, 0.25f) * Env(t - n * 0.05f, 0.001f, n == 2 ? 0.08f : 0.03f) * 0.4f;
                    });
            }
            return new float[1];
        }

        /// <summary>A boom: dark noise with a sinking cutoff, a low rumble and a bit-crushed edge (fewer bits = grittier).</summary>
        private static float[] Blast(int rate, Rng rng, float seconds, float decay, float bright, float rumble, int bits)
        {
            Svf lp = default;
            float steps = 1 << bits;
            return Make(rate, seconds, (t, i) =>
            {
                if ((i & 31) == 0) lp.Set(bright * MathF.Exp(-t / (decay * 0.8f)) + 90f, 0.7f, rate);
                lp.Run(rng.Bipolar());
                float crush = MathF.Round(lp.Low * steps) / steps;
                float boom = MathF.Sin(Dsp.TwoPi * rumble * MathF.Pow(0.7f, t / decay) * t);
                return (crush * 2.2f + lp.Low * 1.5f) * Env(t, 0.002f, decay) + boom * Env(t, 0.004f, decay * 0.9f) * 0.9f;
            });
        }

        private static float Env(float t, float a, float d) => t < a ? t / a : MathF.Exp(-(t - a) / d);

        private static float[] Make(int rate, float seconds, Func<float, int, float> f)
        {
            int n = Math.Max(1, (int)(seconds * rate));
            var a = new float[n];
            float peak = 0f;
            for (int i = 0; i < n; i++) { a[i] = f(i / (float)rate, i); peak = Math.Max(peak, Math.Abs(a[i])); }
            // Same peak for every sound (their levels come from Level), and a tiny fade so none ends with a click.
            float k = peak > 0f ? 0.9f / peak : 0f;
            int fade = Math.Min(n, rate / 500);
            for (int i = 0; i < n; i++) a[i] = Dsp.Soft(a[i] * k) * (i >= n - fade ? (n - i) / (float)Math.Max(1, fade) : 1f);
            return a;
        }
    }
}
