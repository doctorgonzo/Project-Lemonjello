using System;
using Unity.Scripting.LifecycleManagement;

namespace Coachbots.Audio
{
    /// <summary>A small, fast, seedable noise source (xorshift).</summary>
    public struct Rng
    {
        private uint _s;
        public Rng(int seed) { _s = (uint)seed * 2654435761u + 0x9E3779B9u; if (_s == 0) _s = 1; }
        public uint Next() { _s ^= _s << 13; _s ^= _s >> 17; _s ^= _s << 5; return _s; }
        /// <summary>-1..1</summary>
        public float Bipolar() => (Next() >> 8) * (2f / 16777216f) - 1f;
        /// <summary>0..1</summary>
        public float Unit() => (Next() >> 8) * (1f / 16777216f);
        public int Range(int n) => (int)(Unit() * n) % Math.Max(1, n);
        public bool Chance(float p) => Unit() < p;
    }

    public static class Dsp
    {
        public const float TwoPi = 6.2831853f;

        public static float MidiToHz(float note) => 440f * MathF.Pow(2f, (note - 69f) / 12f);
        public static float Db(float db) => MathF.Pow(10f, db / 20f);

        /// <summary>PolyBLEP correction for a band-limited saw or square (t is the phase 0..1, dt the phase step).</summary>
        public static float Blep(float t, float dt)
        {
            if (t < dt) { t /= dt; return t + t - t * t - 1f; }
            if (t > 1f - dt) { t = (t - 1f) / dt; return t * t + t + t + 1f; }
            return 0f;
        }

        public static float Saw(float phase, float dt) => 2f * phase - 1f - Blep(phase, dt);

        public static float Pulse(float phase, float dt, float width)
        {
            float p2 = phase + (1f - width);
            if (p2 >= 1f) p2 -= 1f;
            return Saw(phase, dt) - Saw(p2, dt);
        }

        public static float Tri(float phase) => phase < 0.5f ? 4f * phase - 1f : 3f - 4f * phase;

        /// <summary>A soft clip that stays within -1..1 and is close to straight for quiet signals.</summary>
        public static float Soft(float x)
        {
            if (x > 3f) return 1f;
            if (x < -3f) return -1f;
            float x2 = x * x;
            return x * (27f + x2) / (27f + 9f * x2);
        }

        /// <summary>One coefficient for a one-pole smoother reaching ~63% in the given time.</summary>
        public static float Coef(float seconds, float rate) => seconds <= 0f ? 1f : 1f - MathF.Exp(-1f / (seconds * rate));
    }

    /// <summary>A state-variable filter (Zavalishin's TPT form): stable under fast cutoff changes.</summary>
    public struct Svf
    {
        private float _ic1, _ic2, _a1, _a2, _a3, _k;
        public float Low, Band, High;

        public void Set(float cutoff, float q, float rate)
        {
            cutoff = Math.Clamp(cutoff, 10f, rate * 0.45f);
            float g = MathF.Tan(MathF.PI * cutoff / rate);
            _k = 1f / Math.Max(0.3f, q);
            _a1 = 1f / (1f + g * (g + _k));
            _a2 = g * _a1;
            _a3 = g * _a2;
        }

        public void Run(float x)
        {
            float v3 = x - _ic2;
            float v1 = _a1 * _ic1 + _a2 * v3;
            float v2 = _ic2 + _a2 * _ic1 + _a3 * v3;
            _ic1 = 2f * v1 - _ic1;
            _ic2 = 2f * v2 - _ic2;
            Low = v2; Band = v1; High = x - _k * v1 - v2;
        }

        public void Reset() { _ic1 = _ic2 = 0f; }
    }

    /// <summary>A one-pole low-pass (and, by subtraction, high-pass).</summary>
    public struct OnePole
    {
        private float _a, _z;
        public void Set(float cutoff, float rate) => _a = 1f - MathF.Exp(-Dsp.TwoPi * cutoff / rate);
        public float Low(float x) { _z += _a * (x - _z); return _z; }
        public float High(float x) { _z += _a * (x - _z); return x - _z; }
    }

    /// <summary>An ADSR envelope with a linear attack and exponential decay and release.</summary>
    public struct Adsr
    {
        public float Attack, Decay, Sustain, Release;
        public float Value;
        private int _stage; // 0 idle, 1 attack, 2 decay/sustain, 3 release
        private float _aStep, _dCoef, _rCoef;

        public bool Active => _stage != 0;
        public bool Releasing => _stage == 3;

        public void Start(float rate)
        {
            _aStep = Attack <= 0.0005f ? 1f : 1f / (Attack * rate);
            _dCoef = Dsp.Coef(Math.Max(0.001f, Decay) / 3f, rate);
            _rCoef = Dsp.Coef(Math.Max(0.001f, Release) / 3f, rate);
            _stage = 1;
        }

        public void Stop() { if (_stage != 0) _stage = 3; }

        public float Next()
        {
            switch (_stage)
            {
                case 1:
                    Value += _aStep;
                    if (Value >= 1f) { Value = 1f; _stage = 2; }
                    break;
                case 2:
                    Value += _dCoef * (Sustain - Value);
                    if (Sustain <= 0f && Value < 0.0005f) { Value = 0f; _stage = 0; }
                    break;
                case 3:
                    Value -= _rCoef * Value;
                    if (Value < 0.0005f) { Value = 0f; _stage = 0; }
                    break;
            }
            return Value;
        }
    }

    /// <summary>A delay line with fractional (linearly interpolated) reads.</summary>
    public sealed class DelayLine
    {
        private readonly float[] _buf;
        private int _w;
        public DelayLine(int length) { _buf = new float[Math.Max(4, length)]; }
        public int Length => _buf.Length;

        public void Write(float x) { _buf[_w] = x; if (++_w >= _buf.Length) _w = 0; }

        /// <summary>The sample written <paramref name="delay"/> samples ago (at least 1).</summary>
        public float Read(float delay)
        {
            delay = Math.Clamp(delay, 1f, _buf.Length - 2);
            float pos = _w - delay;
            if (pos < 0f) pos += _buf.Length;
            int i = (int)pos;
            // A position a hair below zero wraps to exactly the length in float: fold it back.
            if (i >= _buf.Length) { i -= _buf.Length; pos -= _buf.Length; }
            if (i < 0) i = 0;
            float f = pos - i;
            int j = i + 1 >= _buf.Length ? 0 : i + 1;
            return _buf[i] + f * (_buf[j] - _buf[i]);
        }

        public void Clear() => Array.Clear(_buf, 0, _buf.Length);
    }

    /// <summary>A Freeverb-style stereo reverb: parallel damped combs, then all-passes.</summary>
    [NoAutoStaticsCleanup]
    public sealed class Reverb
    {
        private sealed class Comb
        {
            private readonly float[] _b; private int _i; private float _store;
            public Comb(int n) { _b = new float[n]; }
            public float Run(float x, float feedback, float damp)
            {
                float y = _b[_i];
                _store = y * (1f - damp) + _store * damp;
                _b[_i] = x + _store * feedback;
                if (++_i >= _b.Length) _i = 0;
                return y;
            }
            public void Clear() { Array.Clear(_b, 0, _b.Length); _store = 0f; }
        }

        private sealed class AllPass
        {
            private readonly float[] _b; private int _i;
            public AllPass(int n) { _b = new float[n]; }
            public float Run(float x)
            {
                float y = _b[_i];
                _b[_i] = x + y * 0.5f;
                if (++_i >= _b.Length) _i = 0;
                return y - x;
            }
            public void Clear() => Array.Clear(_b, 0, _b.Length);
        }

        private static readonly int[] CombLengths = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 };
        private static readonly int[] AllPassLengths = { 556, 441, 341, 225 };
        private const int Spread = 23;

        private readonly Comb[] _cl, _cr;
        private readonly AllPass[] _al, _ar;
        public float Feedback = 0.84f, Damp = 0.3f;

        /// <param name="size">Scales the delay lengths (1 is Freeverb's room at 44.1 kHz).</param>
        public Reverb(int rate, float size, int combs = 8)
        {
            float s = size * rate / 44100f;
            combs = Math.Clamp(combs, 2, CombLengths.Length);
            _cl = new Comb[combs]; _cr = new Comb[combs];
            for (int i = 0; i < combs; i++) { _cl[i] = new Comb((int)(CombLengths[i] * s)); _cr[i] = new Comb((int)((CombLengths[i] + Spread) * s)); }
            _al = new AllPass[AllPassLengths.Length]; _ar = new AllPass[AllPassLengths.Length];
            for (int i = 0; i < AllPassLengths.Length; i++) { _al[i] = new AllPass((int)(AllPassLengths[i] * s)); _ar[i] = new AllPass((int)((AllPassLengths[i] + Spread) * s)); }
        }

        public void Run(float inL, float inR, out float outL, out float outR)
        {
            float x = (inL + inR) * 0.015f;
            float l = 0f, r = 0f;
            for (int i = 0; i < _cl.Length; i++) { l += _cl[i].Run(x, Feedback, Damp); r += _cr[i].Run(x, Feedback, Damp); }
            for (int i = 0; i < _al.Length; i++) { l = _al[i].Run(l); r = _ar[i].Run(r); }
            outL = l; outR = r;
        }

        public void Clear()
        {
            foreach (Comb c in _cl) c.Clear();
            foreach (Comb c in _cr) c.Clear();
            foreach (AllPass a in _al) a.Clear();
            foreach (AllPass a in _ar) a.Clear();
        }
    }
}
