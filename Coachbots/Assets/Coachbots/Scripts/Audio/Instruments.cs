using System;

namespace Coachbots.Audio
{
    /// <summary>The kinds of sound a voice can make.</summary>
    public enum Kind { Pad, Bass, Pluck, Lead, Bell, Kick808, Clap808, Hat, Snare }

    /// <summary>Where a voice is mixed: each bus has its own level, effect sends and sidechain duck.</summary>
    public enum Bus { Pad, Bass, Arp, Lead, Bell, Drums, Snare, Hats }

    /// <summary>One instrument's sound. Times are in seconds, levels 0..1, cutoffs in Hz.</summary>
    public sealed class Patch
    {
        public string Name = "";
        public Kind Kind;
        public Bus Bus;
        public float Level = 0.5f, Pan;
        public float Attack = 0.005f, Decay = 0.3f, Sustain = 0.7f, Release = 0.3f;
        public float Cutoff = 2000f, Resonance = 0.8f;
        /// <summary>How far the filter opens on each note (Hz), falling away over FilterDecay.</summary>
        public float FilterEnv, FilterDecay = 0.2f;
        /// <summary>Detune of the outer oscillators, in cents (pads), or pulse width (plucks).</summary>
        public float Detune = 8f, Width = 0.5f;
        public float VibratoDepth, VibratoRate = 5f, VibratoDelay = 0.3f;
        /// <summary>FM bell: modulator ratio and starting index.</summary>
        public float Ratio = 3.5f, Index = 3f;
        /// <summary>Drums: start pitch, end pitch, pitch fall time.</summary>
        public float PitchStart = 110f, PitchEnd = 45f, PitchFall = 0.04f;
        /// <summary>Cutoff follows a slow LFO by this many Hz (pads).</summary>
        public float FilterLfo, FilterLfoRate = 0.08f;
        /// <summary>A snare or clap: opens the gated reverb when it hits.</summary>
        public bool Gated;

        public Patch Clone() => (Patch)MemberwiseClone();
    }

    /// <summary>One sounding note. Pooled: <see cref="Start"/> reuses it, nothing is allocated while playing.</summary>
    public sealed class Voice
    {
        public Patch Patch;
        public bool Active;
        public float Note;
        public int Gate; // samples left before the release starts
        public long StartedAt;

        private float _vel, _rate, _t, _fenv, _fenvCoef, _lfoPhase;
        private readonly float[] _ph = new float[3];
        private float _modPh;
        private Adsr _amp;
        private Svf _fl, _fr;
        private Rng _rng;
        private float _hpZ, _hpZ2; // hat high-pass state
        private int _ctl;
        private float[] _bright;
        private float _vibRatio = 1f;
        private float _hz, _hatA, _pitchEnv, _pitchCoef, _detune;

        public void Start(Patch p, float note, float velocity, int gateSamples, int rate, int seed, long now, float[] bright)
        {
            _bright = bright;
            Patch = p; Note = note; _vel = velocity; Gate = gateSamples; _rate = rate; StartedAt = now;
            _t = 0f; _ctl = 0; _fenv = 1f; _fenvCoef = Dsp.Coef(Math.Max(0.002f, p.FilterDecay), rate);
            _rng = new Rng(seed);
            for (int i = 0; i < 3; i++) _ph[i] = _rng.Unit();
            _modPh = 0f; _lfoPhase = _rng.Unit();
            _fl.Reset(); _fr.Reset(); _hpZ = _hpZ2 = 0f;
            _hz = Dsp.MidiToHz(note);
            _hatA = 1f - MathF.Exp(-Dsp.TwoPi * 7000f / rate);
            _pitchEnv = 1f; _pitchCoef = MathF.Exp(-1f / (Math.Max(0.002f, p.PitchFall) * rate));
            _detune = MathF.Pow(2f, p.Detune / 1200f);
            _amp = new Adsr { Attack = p.Attack, Decay = p.Decay, Sustain = p.Sustain, Release = p.Release };
            if (p.Kind == Kind.Kick808 || p.Kind == Kind.Clap808 || p.Kind == Kind.Hat || p.Kind == Kind.Snare) { _amp.Attack = 0.0005f; _amp.Sustain = 0f; }
            if (p.Kind == Kind.Pluck || p.Kind == Kind.Bell) _amp.Sustain = Math.Min(_amp.Sustain, p.Sustain);
            _amp.Start(rate);
            Active = true;
        }

        public void Release() { Gate = 0; _amp.Stop(); }

        /// <summary>Adds this voice into the bus buffers.</summary>
        public void Render(float[] l, float[] r, int n)
        {
            Patch p = Patch;
            float panL = MathF.Sqrt(0.5f * (1f - p.Pan)), panR = MathF.Sqrt(0.5f * (1f + p.Pan));
            float gain = p.Level * _vel;
            float dt1 = 1f / _rate;
            for (int i = 0; i < n; i++)
            {
                if (Gate > 0 && --Gate == 0) _amp.Stop();
                float env = _amp.Next();
                if (!_amp.Active) { Active = false; return; }
                if ((_ctl++ & 15) == 0) Control();
                float sl, sr;
                switch (p.Kind)
                {
                    case Kind.Pad: Pad(out sl, out sr); break;
                    case Kind.Bass: sl = sr = Bass(); break;
                    case Kind.Pluck: sl = sr = Pluck(); break;
                    case Kind.Lead: sl = sr = Lead(); break;
                    case Kind.Bell: sl = sr = Bell(); break;
                    case Kind.Kick808: sl = sr = Kick(); break;
                    case Kind.Clap808: sl = sr = Clap(); break;
                    case Kind.Snare: sl = sr = Snare(); break;
                    default: sl = sr = Hat(); break;
                }
                _fenv -= _fenvCoef * _fenv;
                _t += dt1;
                float a = env * gain;
                l[i] += sl * a * panL;
                r[i] += sr * a * panR;
            }
        }

        // Filter coefficients, every 16 samples.
        private void Control()
        {
            Patch p = Patch;
            if (p.Kind == Kind.Lead)
            {
                float vib = _t > p.VibratoDelay ? p.VibratoDepth * Math.Min(1f, (_t - p.VibratoDelay) * 2f) * MathF.Sin(Dsp.TwoPi * p.VibratoRate * _t) : 0f;
                _vibRatio = 1f + vib * 0.0577623f; // semitones to a ratio, near enough for a few tenths
            }
            float cut = p.Cutoff * _bright[(int)p.Bus] + p.FilterEnv * _fenv;
            if (p.FilterLfo > 0f)
            {
                _lfoPhase += p.FilterLfoRate * 16f / _rate;
                if (_lfoPhase >= 1f) _lfoPhase -= 1f;
                cut += p.FilterLfo * MathF.Sin(Dsp.TwoPi * _lfoPhase);
            }
            switch (p.Kind)
            {
                case Kind.Clap808: _fl.Set(1150f, 1.4f, _rate); break;
                case Kind.Snare: _fl.Set(p.Cutoff, 0.8f, _rate); break;
                case Kind.Hat: break;
                default: _fl.Set(cut, p.Resonance, _rate); _fr.Set(cut, p.Resonance, _rate); break;
            }
        }

        private float Step(int i, float hz)
        {
            float dt = hz / _rate;
            float ph = _ph[i] + dt;
            if (ph >= 1f) ph -= 1f;
            _ph[i] = ph;
            return dt;
        }

        private void Pad(out float l, out float r)
        {
            float hz = _hz;
            float d0 = Step(0, hz / _detune), d1 = Step(1, hz), d2 = Step(2, hz * _detune);
            float s0 = Dsp.Saw(_ph[0], d0), s1 = Dsp.Saw(_ph[1], d1), s2 = Dsp.Saw(_ph[2], d2);
            _fl.Run(s0 + 0.7f * s1); _fr.Run(s2 + 0.7f * s1);
            l = _fl.Low * 0.45f; r = _fr.Low * 0.45f;
        }

        private float Bass()
        {
            float hz = _hz;
            float d0 = Step(0, hz), d1 = Step(1, hz * 0.5f);
            float saw = Dsp.Saw(_ph[0], d0);
            float sub = MathF.Sin(Dsp.TwoPi * _ph[1]);
            _fl.Run(saw * 0.6f + sub * 0.9f);
            return Dsp.Soft(_fl.Low * 1.3f) * 0.8f;
        }

        private float Pluck()
        {
            float hz = _hz;
            float d0 = Step(0, hz), d1 = Step(1, hz * 1.003f);
            float s = Dsp.Pulse(_ph[0], d0, Patch.Width) + 0.5f * Dsp.Saw(_ph[1], d1);
            _fl.Run(s);
            return _fl.Low * 0.5f;
        }

        private float Lead()
        {
            Patch p = Patch;
            float hz = _hz * _vibRatio;
            Step(0, hz); Step(1, hz * 2.001f);
            float s = Dsp.Tri(_ph[0]) * 0.8f + MathF.Sin(Dsp.TwoPi * _ph[1]) * 0.15f;
            _fl.Run(s);
            return _fl.Low * 0.7f;
        }

        private float Bell()
        {
            Patch p = Patch;
            float hz = _hz;
            _modPh += hz * p.Ratio / _rate; if (_modPh >= 1f) _modPh -= 1f;
            float idx = p.Index * (0.15f + 0.85f * _fenv);
            Step(0, hz);
            float ph = _ph[0] + idx * MathF.Sin(Dsp.TwoPi * _modPh) / Dsp.TwoPi;
            return MathF.Sin(Dsp.TwoPi * ph) * 0.6f;
        }

        private float Kick()
        {
            Patch p = Patch;
            _pitchEnv *= _pitchCoef;
            float hz = p.PitchEnd + (p.PitchStart - p.PitchEnd) * _pitchEnv;
            Step(0, hz);
            float click = _t < 0.004f ? (1f - _t / 0.004f) * 0.3f * _rng.Bipolar() : 0f;
            return Dsp.Soft(MathF.Sin(Dsp.TwoPi * _ph[0]) * 1.4f) + click;
        }

        private float Clap()
        {
            // Three quick bursts, then a short tail: the 808 clap.
            float t = _t, burst;
            if (t < 0.03f) { float local = t % 0.01f; burst = MathF.Exp(-local * 380f); }
            else burst = 0.6f * MathF.Exp(-(t - 0.03f) * 22f);
            _fl.Run(_rng.Bipolar());
            return _fl.Band * burst * 2.2f;
        }

        private float Snare()
        {
            // The Linn snare: a short pitched body under a longer band of noise.
            _pitchEnv *= _pitchCoef;
            Step(0, Patch.PitchStart * (1f + 0.5f * _pitchEnv));
            float body = MathF.Sin(Dsp.TwoPi * _ph[0]) * MathF.Exp(-_t * 28f);
            _fl.Run(_rng.Bipolar());
            return Dsp.Soft(body * 0.9f + _fl.Band * 1.6f);
        }

        private float Hat()
        {
            // Noise through two cascaded one-pole high-passes (~7 kHz), with its own fast decay.
            float x = _rng.Bipolar();
            float a = _hatA;
            _hpZ += a * (x - _hpZ); float h1 = x - _hpZ;
            _hpZ2 += a * (h1 - _hpZ2); float h2 = h1 - _hpZ2;
            return h2 * 0.9f;
        }
    }
}
