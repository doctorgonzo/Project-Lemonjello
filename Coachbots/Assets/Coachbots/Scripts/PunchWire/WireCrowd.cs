using System;
using Coachbots.Punch;

namespace Coachbots.PunchWire
{
    /// <summary>One spectator's state.</summary>
    public struct Spectator
    {
        /// <summary>Who it's rooting for right now: 0, 1, or -1 for nobody (a neutral).</summary>
        public int Side;
        /// <summary>0-1: how hard it sticks with its fighter when things go badly.</summary>
        public float Loyalty;
        /// <summary>-1 (slumped, groaning) to 1 (on its feet).</summary>
        public float Mood;
        /// <summary>0-1: how strongly its colour shows (fades in when it picks a side).</summary>
        public float Tint;
        /// <summary>The sign it's holding up (null: none) and for how much longer.</summary>
        public string Sign;
        public float SignLeft;
        /// <summary>Phase 12: 0-1, booing and shaking its fists (at a fighter, or the ref).</summary>
        public float Angry;
        /// <summary>Phase 12: bored stiff (arms folded), or doing the slow handclap.</summary>
        public bool Bored, Clapping;
        /// <summary>Phase 12: 0-1, up out of its seat for the Mexican wave.</summary>
        public float Wave;
        /// <summary>Phase 12 (fixed): where it sits between the two fighters' fans, 0 (red's end) to 1 (blue's), clumped round the arena.</summary>
        public float Lean;
        /// <summary>Phase 12 (fixed): 0-1, how quick it is to boo.</summary>
        public float Temper;
        /// <summary>Phase 12: seconds it has wanted to change sides (it goes when this passes its delay: the ripple).</summary>
        public float Pull;
    }

    /// <summary>
    /// The Punch! crowd (phase 8), engine-free. Every spectator picks a side when the fight is set up (fans of each
    /// fighter and neutrals), reacts to the fight's events in near real time (up for a big shot, slumped when its fighter
    /// is hurt), and is more animated the more its fighter is winning or losing. Sentiment shifts: a fighter who
    /// dominates wins the neutrals over, and a beaten fighter's fans can drift neutral. Some hold up signs about what's
    /// happening ("LEFT HOOK!", "HANDS UP!", "TIMBER!"). The view draws them; this only decides what they feel.
    /// </summary>
    public sealed class WireCrowd
    {
        public const int Sides = 4, Rows = 5, PerRow = 20, Count = Sides * Rows * PerRow;
        public const int MaxSigns = 8;
        /// <summary>Damage that counts as a big shot (the crowd's "ooh"): about the top tenth of what lands.</summary>
        public const float BigShot = 2.4f;

        public readonly Spectator[] People = new Spectator[Count];
        /// <summary>Who's on top, -1 (fighter 1) to 1 (fighter 0): recent momentum plus the health gap.</summary>
        public float Dominance { get; private set; }
        public int SignsUp { get; private set; }

        private readonly Random _rng;
        private readonly float[] _momentum = new float[2];
        private readonly string[] _names = new string[2];
        private int _seen;
        private float _hurtCalled0, _hurtCalled1;

        public WireCrowd(int seed, string name0 = null, string name1 = null)
        {
            _rng = new Random(seed * 7 + 3);
            _names[0] = name0; _names[1] = name1;
            // Fans sit together: a lean that runs round the arena (red's end, blue's end) with some mixing, ranked so
            // the share behind each fighter maps straight onto seats.
            double phase = _rng.NextDouble() * Math.PI * 2;
            var raw = new (double v, int i)[Count];
            for (int i = 0; i < Count; i++) raw[i] = (Math.Cos(Angle(i) + phase) * 0.7 + (_rng.NextDouble() - 0.5) * 1.1, i);
            Array.Sort(raw, (a, b) => a.v.CompareTo(b.v));
            for (int r = 0; r < Count; r++) People[raw[r].i].Lean = (r + 0.5f) / Count;
            for (int i = 0; i < Count; i++)
            {
                ref Spectator p = ref People[i];
                p.Side = SideFor(p.Lean, PunchCrowd.StartBase, PunchCrowd.StartBase);
                p.Loyalty = 0.25f + 0.75f * (float)_rng.NextDouble();
                p.Temper = (float)_rng.NextDouble();
                p.Tint = p.Side >= 0 ? 1f : 0f;
            }
        }

        /// <summary>Where seat <paramref name="i"/> is round the ring, in radians (0 to 2 pi, a side at a time).</summary>
        public static float Angle(int i)
        {
            int side = i / (Rows * PerRow), k = i % PerRow;
            return (side + (k + 0.5f) / PerRow) * MathF.PI * 0.5f;
        }

        private static int SideFor(float lean, float red, float blue) => lean < red ? 0 : lean > 1f - blue ? 1 : -1;

        /// <summary>Phase 12: the house, from the fight (null before the first update).</summary>
        public PunchCrowd House { get; private set; }
        /// <summary>Where the Mexican wave is round the arena (radians), while it's going.</summary>
        public float WaveAt { get; private set; }
        public bool WaveOn { get; private set; }
        private float _rippleFrom;
        private int _surgesSeen;

        public int Fans(int side)
        {
            int n = 0;
            foreach (Spectator s in People) if (s.Side == side) n++;
            return n;
        }

        public float AverageMood(int side)
        {
            float sum = 0f; int n = 0;
            foreach (Spectator s in People) if (s.Side == side) { sum += s.Mood; n++; }
            return n > 0 ? sum / n : 0f;
        }

        public void Update(PunchMatch m, float dt)
        {
            if (dt <= 0f) return;
            for (; _seen < m.Events.Count; _seen++) React(m, m.Events[_seen]);

            // Who's on top: who's been landing lately (fades over half a minute or so), the cards, and the knockdowns.
            for (int i = 0; i < 2; i++) _momentum[i] *= MathF.Exp(-dt * 0.04f);
            int cards = 0;
            foreach (int[] card in m.RoundScores) cards += Math.Sign(card[0] - card[1]);
            float health = (m.Fighters[0].Health - m.Fighters[1].Health) / m.Config.MaxHealth;
            Dominance = Math.Clamp(MathF.Tanh((_momentum[0] - _momentum[1]) * 0.6f) * 0.7f + cards * 0.2f + health * 0.3f, -1f, 1f);

            // A fighter in trouble: its fans shout for the guard, the other side smells it.
            CheckHurt(m, 0, ref _hurtCalled0);
            CheckHurt(m, 1, ref _hurtCalled1);

            // Phase 12: the house decides who's behind whom and who's booing; each seat follows, a beat behind the
            // seats nearer where the swing started (so a swing travels round the arena).
            PunchCrowd h = House = m.Crowd;
            if (h.Surges != _surgesSeen)
            {
                _surgesSeen = h.Surges;
                _rippleFrom = h.SurgeAt * 0.618034f % 1f * MathF.PI * 2f;
            }
            float sup0 = h.Support[0], sup1 = h.Support[1];
            float boo0 = 1f - sup0 > 0.01f ? h.Booing(0) / (1f - sup0) : 0f, boo1 = 1f - sup1 > 0.01f ? h.Booing(1) / (1f - sup1) : 0f;
            float surge = h.SurgeSide >= 0 ? h.SurgeStrength : 0f;
            // The wave: a bored house (not yet the handclap) sends one round; it stops when something happens.
            WaveOn = h.Dull > 0.3f && h.Dull < 0.55f && m.Phase == PunchPhase.Fighting;
            if (WaveOn) WaveAt = (WaveAt + dt * 1.1f) % (MathF.PI * 2f);

            float relax = 1f - MathF.Exp(-dt * 0.8f);
            int signs = 0;
            for (int i = 0; i < Count; i++)
            {
                ref Spectator s = ref People[i];
                int want = SideFor(s.Lean, sup0, sup1);
                if (want != s.Side)
                {
                    float gap = MathF.Abs(Angle(i) - _rippleFrom);
                    gap = MathF.Min(gap, MathF.PI * 2f - gap);
                    s.Pull += dt;
                    if (s.Pull >= 0.1f + 0.55f * gap + 0.2f * s.Loyalty) { s.Side = want; s.Pull = 0f; }
                }
                else s.Pull = 0f;
                s.Tint += ((s.Side >= 0 ? 1f : 0f) - s.Tint) * (1f - MathF.Exp(-dt * 3f));

                // Angry: at a fighter it isn't behind, or at the ref; quick tempers first.
                float angry = 0f;
                if (s.Side != 0 && s.Temper < boo0) angry = 1f;
                if (s.Side != 1 && s.Temper < boo1) angry = 1f;
                if (s.Temper < h.RefAnger * (s.Side >= 0 && m.Result != null && m.Result.Winner == s.Side ? 0.2f : 1f)) angry = 1f;
                s.Angry += (angry - s.Angry) * (1f - MathF.Exp(-dt * 4f));
                s.Clapping = h.SlowHandclap && s.Angry < 0.5f;
                s.Bored = h.Dull > 0.3f && !s.Clapping && s.Angry < 0.5f;
                if (WaveOn)
                {
                    float gap = MathF.Abs(Angle(i) - WaveAt);
                    gap = MathF.Min(gap, MathF.PI * 2f - gap);
                    s.Wave = MathF.Exp(-gap * gap / 0.06f);
                }
                else s.Wave *= MathF.Exp(-dt * 4f);

                // The more its fighter is winning (or surging), the more it shows; booing isn't cheering.
                float baseline = s.Side >= 0 ? Leading(s.Side) * 0.45f + (h.SurgeSide == s.Side ? surge * 0.8f : h.SurgeSide >= 0 ? -surge * 0.4f : 0f) : 0.3f * h.Heat - 0.15f;
                baseline -= 0.5f * s.Angry;
                s.Mood += (baseline - s.Mood) * relax;
                s.Mood = Math.Clamp(s.Mood, -1f, 1f);

                if (s.Sign != null)
                {
                    s.SignLeft -= dt;
                    if (s.SignLeft <= 0f) s.Sign = null; else signs++;
                }
            }
            SignsUp = signs;
        }

        /// <summary>How well side <paramref name="side"/>'s fighter is doing, -1 to 1.</summary>
        public float Leading(int side) => side == 0 ? Dominance : -Dominance;

        private void CheckHurt(PunchMatch m, int f, ref float called)
        {
            float h = m.Fighters[f].Health / m.Config.MaxHealth;
            if (h < 0.35f && called == 0f)
            {
                called = 1f;
                Signs(f, 3, "HANDS UP!", "COVER UP!", "HOLD ON!");
                Signs(1 - f, 2, "FINISH HIM!", "HE'S HURT!");
            }
            else if (h > 0.5f) called = 0f;
        }

        private void React(PunchMatch m, PunchEvent e)
        {
            switch (e.Type)
            {
                case PunchEventType.Landed:
                {
                    int a = e.Fighter;
                    bool body = e.Punch == PunchType.LeadBodyHook || e.Punch == PunchType.RearBodyHook;
                    bool big = e.Value >= (body ? BigShot * 0.75f : BigShot); // a body shot that big doubles him over
                    _momentum[a] += e.Value * 0.02f;
                    Cheer(a, big ? 0.55f : 0.12f, big);
                    if (big && _rng.NextDouble() < 0.6)
                    {
                        string text = e.Punch switch
                        {
                            PunchType.LeadHook => "LEFT HOOK!",
                            PunchType.RearHook => "RIGHT HAND!",
                            PunchType.Cross => "THE RIGHT!",
                            PunchType.Uppercut => "UPPERCUT!",
                            PunchType.LeadBodyHook or PunchType.RearBodyHook => "BODY!",
                            _ => "JAB!",
                        };
                        Signs(a, 1, text);
                    }
                    else if (e.Punch == PunchType.Jab && _rng.NextDouble() < 0.03) Signs(a, 1, "JAB! JAB!");
                    break;
                }
                case PunchEventType.Countered:
                    _momentum[e.Fighter] += 0.04f;
                    Cheer(e.Fighter, 0.35f, true);
                    break;
                case PunchEventType.Slipped:
                case PunchEventType.Ducked:
                    Cheer(e.Fighter, 0.1f, false);
                    break;
                case PunchEventType.Knockdown:
                {
                    int down = e.Fighter;
                    _momentum[1 - down] += 1.2f;
                    Cheer(1 - down, 1f, true);
                    Signs(1 - down, 3, "TIMBER!", _names[down] != null ? "DOWN GOES " + _names[down] : "DOWN HE GOES!", "STAY DOWN!");
                    Signs(down, 2, "GET UP!", "GET UP!");
                    break;
                }
                case PunchEventType.GetUp:
                    Cheer(e.Fighter, 0.6f, true);
                    break;
                case PunchEventType.KnockOut:
                case PunchEventType.TechnicalKnockOut:
                    _momentum[1 - e.Fighter] += 1f;
                    Cheer(1 - e.Fighter, 1f, true);
                    Signs(1 - e.Fighter, 4, "K.O.!", "CHAMP!", "GOODNIGHT!");
                    break;
                case PunchEventType.RoundEnd:
                    if (_rng.NextDouble() < 0.7)
                    {
                        int leader = Dominance >= 0f ? 0 : 1;
                        Signs(leader, 2, _names[leader] != null ? "GO " + _names[leader] + "!" : "LET'S GO!");
                    }
                    break;
            }
        }

        /// <summary>Fans of <paramref name="side"/> jump, the other fans sag; neutrals only rise for the big ones.</summary>
        private void Cheer(int side, float amount, bool big)
        {
            for (int i = 0; i < Count; i++)
            {
                ref Spectator s = ref People[i];
                if (s.Side == side) s.Mood += amount * (0.7f + 0.3f * s.Loyalty);
                else if (s.Side >= 0) s.Mood -= amount * 0.7f;
                else if (big) s.Mood += amount * 0.6f;
                s.Mood = Math.Clamp(s.Mood, -1f, 1f);
            }
        }

        /// <summary>A few of one side's fans hold up signs (never more than <see cref="MaxSigns"/> at once).</summary>
        private void Signs(int side, int count, params string[] texts)
        {
            int up = 0;
            foreach (Spectator s in People) if (s.Sign != null) up++;
            for (int k = 0; k < count && up < MaxSigns; k++)
            {
                for (int tries = 0; tries < 30; tries++)
                {
                    int i = _rng.Next(Count);
                    ref Spectator s = ref People[i];
                    if (s.Side != side || s.Sign != null) continue;
                    s.Sign = texts[_rng.Next(texts.Length)];
                    s.SignLeft = 3.5f + 2.5f * (float)_rng.NextDouble();
                    s.Mood = MathF.Max(s.Mood, 0.5f);
                    up++;
                    break;
                }
            }
        }
    }
}
