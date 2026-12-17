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
            for (int i = 0; i < Count; i++)
            {
                double r = _rng.NextDouble();
                People[i] = new Spectator
                {
                    Side = r < 0.36 ? 0 : r < 0.72 ? 1 : -1,
                    Loyalty = 0.25f + 0.75f * (float)_rng.NextDouble(),
                };
                People[i].Tint = People[i].Side >= 0 ? 1f : 0f;
            }
        }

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

            float relax = 1f - MathF.Exp(-dt * 0.8f);
            float drift = dt * 0.08f;
            int signs = 0;
            for (int i = 0; i < Count; i++)
            {
                ref Spectator s = ref People[i];
                // Sentiment shifts: neutrals go to a dominant fighter; the loyal-light give up on a beaten one.
                if (s.Side < 0 && MathF.Abs(Dominance) > 0.35f && _rng.NextDouble() < drift * MathF.Abs(Dominance) * (1.2f - s.Loyalty))
                    s.Side = Dominance > 0f ? 0 : 1;
                else if (s.Side >= 0 && Leading(s.Side) < -0.6f && _rng.NextDouble() < drift * 0.6f * (1f - s.Loyalty))
                    s.Side = -1;
                s.Tint += ((s.Side >= 0 ? 1f : 0f) - s.Tint) * (1f - MathF.Exp(-dt * 1.5f));

                // The more its fighter is winning (or losing), the more it shows.
                float baseline = s.Side >= 0 ? Leading(s.Side) * 0.55f : 0f;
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
