using System;
using System.Collections.Generic;

namespace Coachbots.Punch
{
    /// <summary>
    /// Ringside commentary (phase 8), engine-free: a line now and then about what's happening, from the events and the
    /// fighters' state. Big moments (knockdowns, the finish) always get a line; ordinary ones wait their turn so it never
    /// chatters. Deterministic per fight. The player's fighter is "YOUR FIGHTER" when it has no name of its own.
    /// </summary>
    public sealed class PunchCommentary
    {
        public const float MinGap = 2.8f, Quiet = 11f;

        private readonly Random _rng;
        private int _seen, _lastTick = -100000, _lastPriority;
        private readonly int[] _bodyLanded = new int[2], _jabsLanded = new int[2];
        private readonly bool[] _gasCalled = new bool[2], _eyeCalled = new bool[2];

        /// <summary>The latest line, and the tick it was said at.</summary>
        public string Line { get; private set; }
        public int LineTick { get; private set; } = -1;
        public int Count { get; private set; }

        public PunchCommentary(int seed) { _rng = new Random(seed * 13 + 5); }

        private static string Name(PunchMatch m, int f)
        {
            string n = m.Fighters[f].Name;
            return string.IsNullOrEmpty(n) || n == "YOU" ? "YOUR FIGHTER" : n.ToUpperInvariant();
        }

        private int _showboats;
        private string Pick(params string[] lines) => lines[_rng.Next(lines.Length)];

        /// <summary>Reads what's new; returns true when there's a new line.</summary>
        /// <summary>How big the moment behind the last line was (4 and up: it talks over anything).</summary>
        public int Priority { get; private set; }

        public bool Update(PunchMatch m)
        {
            string best = null;
            int bestPriority = 0;
            void Offer(int priority, string line) { if (priority > bestPriority) { bestPriority = priority; best = line; } }

            for (; _seen < m.Events.Count; _seen++)
            {
                PunchEvent e = m.Events[_seen];
                bool someone = e.Fighter == 0 || e.Fighter == 1;
                string a = someone ? Name(m, e.Fighter) : "", b = someone ? Name(m, 1 - e.Fighter) : "";
                switch (e.Type)
                {
                    case PunchEventType.Landed:
                        if (e.Punch == PunchType.LeadBodyHook || e.Punch == PunchType.RearBodyHook) _bodyLanded[e.Fighter]++;
                        if (e.Punch == PunchType.Jab) _jabsLanded[e.Fighter]++;
                        if (e.Value >= 2.6f)
                            Offer(2, e.Punch switch
                            {
                                PunchType.Uppercut => Pick($"UPPERCUT! {a} FINDS THE CHIN!", $"{a} COMES UP THE MIDDLE!"),
                                PunchType.RearHook => Pick($"BIG RIGHT HAND FROM {a}!", $"{a} LANDS THE RIGHT HOOK!"),
                                PunchType.LeadHook => Pick($"{a} WITH A CRACKING LEFT HOOK!", $"LEFT HOOK LANDS FOR {a}!"),
                                PunchType.Cross => Pick($"STRAIGHT RIGHT FROM {a}!", $"{a} SPLITS THE GUARD!"),
                                PunchType.LeadBodyHook or PunchType.RearBodyHook => Pick($"{a} DIGS ONE DOWNSTAIRS!", $"THAT BODY SHOT HURT {b}!"),
                                _ => $"{a} SNAPS {b}'S HEAD BACK!",
                            });
                        break;
                    case PunchEventType.Countered:
                        Offer(2, Pick($"{a} MAKES HIM PAY!", $"BEAUTIFUL COUNTER FROM {a}!", $"{b} WALKED RIGHT INTO THAT ONE!"));
                        break;
                    case PunchEventType.Slipped:
                        if (_rng.NextDouble() < 0.15) Offer(1, Pick($"{a} SLIPS IT!", $"NICE HEAD MOVEMENT FROM {a}."));
                        break;
                    // Phase 9.
                    case PunchEventType.Stunned:
                        Offer(4, Pick($"{a} IS HURT!", $"{a} IS WOBBLED!", $"{a}'S LEGS ARE GONE!", $"{b} HAS HIM IN TROUBLE!"));
                        break;
                    case PunchEventType.HaymakerLanded:
                        Offer(3, Pick($"WHAT A HAYMAKER FROM {a}!", $"{a} SAT DOWN ON THAT ONE!", $"{a} LOADED UP AND LANDED!"));
                        break;
                    case PunchEventType.Parried:
                        if (_rng.NextDouble() < 0.25) Offer(1, Pick($"{a} PICKS IT OFF.", $"CAUGHT ON THE GLOVES BY {a}.", $"{a} PARRIES AND STAYS READY."));
                        break;
                    case PunchEventType.Weaved:
                        if (_rng.NextDouble() < 0.2) Offer(1, Pick($"{a} ROLLS UNDER IT.", $"{a} BOBS AND WEAVES.", $"{b} SWINGS AT AIR."));
                        break;
                    case PunchEventType.StunCleared:
                        if (_rng.NextDouble() < 0.5) Offer(2, Pick($"{a} SHAKES IT OFF.", $"{a}'S HEAD IS CLEARING."));
                        break;
                    case PunchEventType.Clinch:
                        Offer(1, Pick("AND THEY'RE TIED UP.", $"{a} HOLDS ON.", "THE REF WILL HAVE TO BREAK THEM."));
                        break;
                    case PunchEventType.Knockdown:
                        Offer(5, e.Value > 0.5f ? Pick($"{a} GOES DOWN FROM A BODY SHOT!", $"{a} IS DOUBLED OVER ON THE CANVAS!") : Pick($"{a} IS DOWN!", $"DOWN GOES {a}!"));
                        break;
                    case PunchEventType.GetUp:
                        Offer(4, Pick($"{a} BEATS THE COUNT!", $"{a} IS UP AT {(int)e.Value}!"));
                        break;
                    case PunchEventType.KnockOut:
                        Offer(6, Pick($"IT'S ALL OVER! {b} WINS BY KNOCKOUT!", $"{a} ISN'T GETTING UP! {b} WINS IT!"));
                        break;
                    case PunchEventType.TechnicalKnockOut:
                        Offer(6, $"THE REFEREE STOPS IT! {b} WINS BY TKO!");
                        break;
                    // Phase 12: playing to the crowd (every third one gets a line, or it'd never stop).
                    case PunchEventType.Showboat:
                        if (_showboats++ % 3 == 0)
                            Offer(1, Pick($"{a} DROPS THE HANDS AND WAVES {b} IN!", $"LOOK AT {a}, PLAYING TO THE CROWD!", $"{a} IS SHOWBOATING! HALF THE HOUSE LOVES IT!", $"{a} IS HAVING FUN OUT THERE. {b} ISN'T."));
                        break;
                    // Phase 10: fouls and the ref. Foul events name the fouler; a cut names the cut man.
                    case PunchEventType.Foul:
                        {
                            var k = (FoulKind)(int)e.Value;
                            if (k == FoulKind.Holding) break;
                            Offer(2, k switch
                            {
                                FoulKind.LowBlow => Pick($"THAT WAS LOW FROM {a}!", $"{a} STRAYS BELOW THE BELT!", $"OOH, {b} FELT THAT ONE DOWNSTAIRS... WAY DOWNSTAIRS."),
                                FoulKind.Headbutt => Pick($"{a} LEADS WITH THE HEAD!", $"A NASTY BUTT FROM {a}!"),
                                FoulKind.Rabbit => Pick($"{a} HITS BEHIND THE HEAD!", $"RABBIT PUNCH FROM {a}!"),
                                FoulKind.HoldHit => Pick($"{a} IS HOLDING AND HITTING.", $"{a} WORKING DIRTY IN THE CLINCH."),
                                FoulKind.Late => Pick($"{a} LET ONE GO AFTER THE BELL!", $"A CHEAP SHOT FROM {a}!"),
                                _ => $"{a} BENDING THE RULES.",
                            });
                        }
                        break;
                    case PunchEventType.Warning:
                        Offer(3, Pick($"THE REFEREE WARNS {a}.", $"{a} GETS A FINGER WAGGED AT HIM.", $"THAT'S A WARNING FOR {a}."));
                        break;
                    case PunchEventType.PointDeducted:
                        Offer(4, Pick($"THE REFEREE TAKES A POINT FROM {a}!", $"{a} LOSES A POINT!"));
                        break;
                    case PunchEventType.Disqualified:
                        Offer(6, Pick($"THAT'S IT! {a} IS DISQUALIFIED!", $"THE REFEREE HAS SEEN ENOUGH! {a} IS THROWN OUT!"));
                        break;
                    case PunchEventType.RefBreak:
                        if (_rng.NextDouble() < 0.3) Offer(1, Pick("THE REFEREE STEPS IN.", "BREAK!", "THE REF PULLS THEM APART."));
                        break;
                    case PunchEventType.RefTime:
                        Offer(3, someone ? $"TIME OUT, {a} NEEDS A MOMENT." : "THE REFEREE CALLS TIME.");
                        break;
                    case PunchEventType.RefWatching:
                        if (_rng.NextDouble() < 0.6) Offer(2, Pick($"THE REFEREE HAS HIS EYE ON {a} NOW.", $"{b}'S CORNER IS LETTING THE REF KNOW."));
                        break;
                    case PunchEventType.CornerWarned:
                        Offer(3, Pick($"THE REFEREE TELLS {a}'S CORNER TO PIPE DOWN.", $"{a}'S CORNER IS ON THIN ICE WITH THE REF."));
                        break;
                    case PunchEventType.HeadClash:
                        Offer(3, Pick("A CLASH OF HEADS!", "OUCH, THEY BUMPED HEADS."));
                        break;
                    case PunchEventType.Cut:
                        Offer(3, Pick($"{a} IS CUT!", $"THERE'S BLOOD, {a} IS CUT OVER THE {(e.Side == Side.Left ? "LEFT" : "RIGHT")} EYE!"));
                        break;
                    case PunchEventType.DoctorCheck:
                        Offer(e.Value > 0.5f ? 6 : 3, e.Value > 0.5f ? $"THE DOCTOR HAS STOPPED IT! {a} CAN'T CONTINUE!" : $"THE DOCTOR LOOKS AT {a}'S CUT... HE'LL LET IT GO ON.");
                        break;
                    case PunchEventType.RefStoppage:
                        Offer(6, Pick($"THE REFEREE WAVES IT OFF! {a} CAN'T DEFEND HIMSELF!", $"IT'S STOPPED! {a} HAS TAKEN TOO MUCH!"));
                        break;
                    case PunchEventType.RoundEnd:
                        Offer(3, $"THAT'S THE BELL FOR ROUND {e.Round}.");
                        _bodyLanded[0] = _bodyLanded[1] = _jabsLanded[0] = _jabsLanded[1] = 0;
                        break;
                }
            }

            // In a lull, the state of things.
            float since = (m.Tick - _lastTick) / (float)m.Config.TickRate;
            if (best == null && since >= Quiet && m.Phase == PunchPhase.Fighting)
            {
                for (int f = 0; f < 2 && best == null; f++)
                {
                    PunchFighter x = m.Fighters[f];
                    string n = Name(m, f), o = Name(m, 1 - f);
                    if (!_gasCalled[f] && x.Stamina < 0.3f * m.Config.MaxStamina) { _gasCalled[f] = true; Offer(1, Pick($"{n} IS RUNNING OUT OF GAS.", $"{n}'S HANDS ARE GETTING HEAVY.")); }
                    else if (!_eyeCalled[f] && MathF.Max(x.Eye[0], x.Eye[1]) > 0.5f) { _eyeCalled[f] = true; Offer(1, $"{n}'S {(x.Eye[0] > x.Eye[1] ? "LEFT" : "RIGHT")} EYE IS SWELLING SHUT."); }
                    else if (_bodyLanded[f] >= 6) { _bodyLanded[f] = 0; Offer(1, Pick($"{n} IS INVESTING IN THE BODY.", $"{n} KEEPS GOING DOWNSTAIRS.")); }
                    else if (_jabsLanded[f] >= 8) { _jabsLanded[f] = 0; Offer(1, Pick($"{n} IS WINNING THE JAB BATTLE.", $"{o} CAN'T GET PAST THAT JAB.")); }
                }
            }

            if (best == null) return false;
            // Big moments always speak; the rest wait for a gap, and never talk over a bigger line.
            bool urgent = bestPriority >= 4;
            if (!urgent && (since < MinGap || (since < MinGap * 1.5f && bestPriority < _lastPriority))) return false;
            Line = best; LineTick = m.Tick; _lastTick = m.Tick; _lastPriority = bestPriority; Priority = bestPriority; Count++;
            return true;
        }
    }
}
