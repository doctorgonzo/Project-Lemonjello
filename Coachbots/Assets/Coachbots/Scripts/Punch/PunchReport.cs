using System;
using System.Collections.Generic;
using System.Text;

namespace Coachbots.Punch
{
    /// <summary>One fighter's numbers over a stretch of the fight (a round, or all of it), counted from the event log.</summary>
    public sealed class FighterLine
    {
        public int Thrown, Landed, HeadLanded, BodyLanded, Blocked, Evaded, Counters, KnockdownsScored, Clinches;
        /// <summary>Phase 9: perfect blocks (also in Blocked), head shots weaved (also in Evaded), stuns caused, haymakers thrown and landed.</summary>
        public int Parried, Weaved, StunsScored, Haymakers, HaymakersLanded;
        /// <summary>Phase 10 fair play: fouls thrown (holding not counted), fouls the ref saw, warnings and points taken off.</summary>
        public int Fouls, FoulsSeen, Warnings, PointsOff;
        public float Damage;
        public readonly int[] ThrownByType = new int[7];

        /// <summary>Landed as a share of thrown, 0-1.</summary>
        public float Accuracy => Thrown > 0 ? (float)Landed / Thrown : 0f;
    }

    /// <summary>
    /// Reads the fight's event log into the numbers the screens show: per-round lines for the between-rounds card and
    /// the result screen, and the orders card text. Engine-free so SimRunner checks it against the sim's own totals.
    /// </summary>
    public static class PunchReport
    {
        /// <summary>Both fighters' lines for one round (1-based), or the whole fight when round is 0.</summary>
        public static FighterLine[] Lines(IReadOnlyList<PunchEvent> events, int round = 0)
        {
            var lines = new[] { new FighterLine(), new FighterLine() };
            foreach (PunchEvent e in events)
            {
                if (round > 0 && e.Round != round) continue;
                if (e.Fighter < 0 || e.Fighter > 1) continue;
                FighterLine me = lines[e.Fighter], them = lines[1 - e.Fighter];
                switch (e.Type)
                {
                    case PunchEventType.Thrown:
                        me.Thrown++; me.ThrownByType[(int)e.Punch]++;
                        break;
                    case PunchEventType.Landed:
                        me.Landed++; me.Damage += e.Value;
                        if (IsBody(e.Punch)) me.BodyLanded++; else me.HeadLanded++;
                        break;
                    case PunchEventType.Countered: me.Counters++; break;
                    // Defence events name the defender.
                    case PunchEventType.Blocked: me.Blocked++; break;
                    case PunchEventType.Parried: me.Blocked++; me.Parried++; break;
                    case PunchEventType.Weaved: me.Evaded++; me.Weaved++; break;
                    case PunchEventType.Stunned: them.StunsScored++; break;
                    case PunchEventType.Haymaker: me.Haymakers++; break;
                    case PunchEventType.HaymakerLanded: me.HaymakersLanded++; break;
                    case PunchEventType.Slipped:
                    case PunchEventType.Ducked:
                    case PunchEventType.SteppedBack: me.Evaded++; break;
                    // A knockdown names the fighter who went down.
                    case PunchEventType.Knockdown: them.KnockdownsScored++; break;
                    case PunchEventType.Clinch: me.Clinches++; break;
                    case PunchEventType.Foul: if ((FoulKind)(int)e.Value != FoulKind.Holding) me.Fouls++; break;
                    case PunchEventType.FoulSeen: if ((FoulKind)(int)e.Value != FoulKind.Holding) me.FoulsSeen++; break;
                    case PunchEventType.Warning: me.Warnings++; break;
                    case PunchEventType.PointDeducted: me.PointsOff++; break;
                }
            }
            return lines;
        }

        public static bool IsBody(PunchType t) => t == PunchType.LeadBodyHook || t == PunchType.RearBodyHook;

        public static string PunchName(PunchType t) => t switch
        {
            PunchType.Jab => "JAB",
            PunchType.Cross => "RIGHT HAND",
            PunchType.LeadHook => "LEFT HOOK",
            PunchType.RearHook => "RIGHT HOOK",
            PunchType.Uppercut => "UPPERCUT",
            PunchType.LeadBodyHook => "LEFT TO THE BODY",
            PunchType.RearBodyHook => "RIGHT TO THE BODY",
            _ => t.ToString().ToUpperInvariant(),
        };

        /// <summary>
        /// The orders card's chips, in reading order: guard and aggression always; the rest only when they differ from
        /// the default, so a glance shows what the corner actually asked for.
        /// </summary>
        public static List<string> OrderChips(PunchOrders o)
        {
            var chips = new List<string>
            {
                "GUARD " + (o.Guard == Guard.High ? "HIGH" : o.Guard == Guard.Low ? "LOW" : "NORMAL"),
                o.Aggression switch
                {
                    Aggression.Survive => "SURVIVE",
                    Aggression.Patient => "PATIENT",
                    Aggression.Pressure => "PRESSURE",
                    Aggression.AllOut => "ALL OUT",
                    _ => "STEADY",
                },
            };
            switch (o.Target)
            {
                case Target.Head: chips.Add("HEAD"); break;
                case Target.Body: chips.Add("BODY"); break;
                case Target.LeftSide: chips.Add("HIS LEFT SIDE"); break;
                case Target.RightSide: chips.Add("HIS RIGHT SIDE"); break;
            }
            if (o.Range == RangePref.Inside) chips.Add("INSIDE");
            else if (o.Range == RangePref.Outside) chips.Add("OUTSIDE");
            if (o.Head == HeadMove.Weave) chips.Add("BOB AND WEAVE");
            else if (o.Head == HeadMove.Still) chips.Add("PLANTED");
            if (o.Combo == ComboStyle.Singles) chips.Add("SINGLE SHOTS");
            else if (o.Combo == ComboStyle.Combos) chips.Add(o.Pattern != 0 ? PatternName(o.Pattern) : "IN BUNCHES");
            if (o.Tempo == Tempo.Busy) chips.Add("BUSY");
            else if (o.Tempo == Tempo.Slow) chips.Add("SLOW");
            string focus = FocusName(o.Focus);
            if (focus != null) chips.Add(focus);
            if (o.Dirty != DirtyLevel.Clean) chips.Add((o.Dirty == DirtyLevel.Dirty ? "FIGHT DIRTY" : "SNEAKY FOULS") + (o.Foul != FoulKind.Any && o.Foul != FoulKind.None ? ": " + FoulWord(o.Foul) : ""));
            if (o.Showboat) chips.Add("SHOWBOAT");
            if (o.GetUpAtCount > 0) chips.Add($"UP AT {o.GetUpAtCount}");
            return chips;
        }

        private static string FoulWord(FoulKind f) => f switch
        {
            FoulKind.LowBlow => "LOW BLOWS",
            FoulKind.Headbutt => "HEADBUTTS",
            FoulKind.Rabbit => "RABBIT PUNCHES",
            FoulKind.HoldHit => "HOLD AND HIT",
            FoulKind.Late => "LATE SHOTS",
            _ => "HOLDING",
        };

        /// <summary>
        /// The card for a fighter as he is now: each chip, and whether his body can do it. He was told to bob and weave
        /// but his legs are gone, or to keep busy with cracked ribs: the order stands, and the card shows it isn't happening.
        /// </summary>
        public static List<(string text, bool able)> CardChips(PunchMatch m, int fighter)
        {
            PunchFighter f = m.Fighters[fighter];
            PunchOrders o = f.Orders;
            var cant = new HashSet<string>();
            void Try(PunchOrders part, bool stopped)
            {
                if (!stopped) return;
                List<string> chips = OrderChips(part);
                if (part.Aggression != Aggression.Steady) cant.Add(chips[1]);
                for (int i = 2; i < chips.Count; i++) cant.Add(chips[i]);
            }
            void Part(PunchOrders part) => Try(part, PunchVoice.Limit(part, f, m.Config) != null);
            if (o.Head == HeadMove.Weave) Try(new PunchOrders { Head = HeadMove.Weave }, m.HeadOf(f) != HeadMove.Weave);
            if (o.Aggression != Aggression.Steady) Part(new PunchOrders { Aggression = o.Aggression });
            if (o.Tempo != Tempo.Normal) Part(new PunchOrders { Tempo = o.Tempo });
            if (o.Focus != Focus.None) Part(new PunchOrders { Focus = o.Focus });
            var card = new List<(string, bool)>();
            foreach (string c in OrderChips(o)) card.Add((c, !cant.Contains(c)));
            return card;
        }

        private static readonly string[] PatternWords = { "JAB", "CROSS", "HOOK", "RIGHT HOOK", "UPPERCUT", "BODY HOOK", "RIGHT TO THE BODY" };

        /// <summary>A called combination for the plan chips: "ONE-TWO", "JAB, CROSS, HOOK".</summary>
        public static string PatternName(int packed)
        {
            if (packed == PunchOrders.Pack(PunchType.Jab, PunchType.Cross)) return "ONE-TWO";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < PunchOrders.MaxPattern; i++)
            {
                int code = (packed >> (i * 4)) & 15;
                if (code < 1 || code > PatternWords.Length) break;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(PatternWords[code - 1]);
            }
            return sb.ToString();
        }

        public static string FocusName(Focus f) => f switch
        {
            Focus.CounterRight => "COUNTER THE RIGHT",
            Focus.WorkJab => "WORK THE JAB",
            Focus.GoForKO => "GO FOR THE KO",
            Focus.ClinchWhenHurt => "CLINCH WHEN HURT",
            Focus.CircleLeft => "CIRCLE LEFT",
            Focus.CircleRight => "CIRCLE RIGHT",
            Focus.StayOffRopes => "OFF THE ROPES",
            Focus.ProtectLeft => "PROTECT LEFT",
            Focus.ProtectRight => "PROTECT RIGHT",
            Focus.Parry => "PARRY",
            Focus.CounterJab => "COUNTER THE JAB",
            Focus.CounterHook => "COUNTER THE HOOK",
            Focus.CounterAny => "COUNTER ANYTHING",
            _ => null,
        };

        public static string OrdersCard(PunchOrders o) => string.Join("  ·  ", OrderChips(o));

        /// <summary>Seconds until the corner can be heard again (0 when it can), from the fighter's last order.</summary>
        public static float CooldownLeft(PunchMatch m, int fighter)
        {
            if (m.Phase != PunchPhase.Fighting) return 0f;
            PunchConfig c = m.Config;
            float left = c.OrderCooldownSeconds - (m.Tick - m.Fighters[fighter].LastOrderTick) / (float)c.TickRate;
            return Math.Max(0f, left);
        }

        /// <summary>How the fight ended, in the result screen's words.</summary>
        public static string Headline(PunchMatch m)
        {
            PunchResult r = m.Result;
            if (r == null) return "";
            if (r.Ending == FightEnding.NoContest) return "NO CONTEST";
            if (r.Winner < 0) return r.Ending == FightEnding.TechnicalDecision ? "TECHNICAL DRAW" : "DRAW";
            string w = m.Fighters[r.Winner].Name.ToUpperInvariant();
            string wins = w == "YOU" ? "WIN" : "WINS";
            return r.Ending switch
            {
                FightEnding.KnockOut => $"{w} {wins} BY KNOCKOUT",
                FightEnding.TechnicalKnockOut => $"{w} {wins} BY TKO",
                FightEnding.Disqualification => $"{w} {wins} BY DISQUALIFICATION",
                FightEnding.TechnicalDecision => $"{w} {wins} A TECHNICAL DECISION",
                _ => $"{w} {wins} ON POINTS",
            };
        }

        /// <summary>Round and time of the ending, like "ROUND 2 · 1:47"; for decisions, the scorecard total.</summary>
        public static string HeadlineDetail(PunchMatch m)
        {
            PunchResult r = m.Result;
            if (r == null) return "";
            if (r.Ending == FightEnding.Decision || r.Ending == FightEnding.Draw)
                return $"AFTER {m.RoundsTotal} ROUNDS  ·  {r.Points[0]}-{r.Points[1]}";
            if (r.Ending == FightEnding.TechnicalDecision) return $"STOPPED ON A CUT IN ROUND {r.Round}  ·  {r.Points[0]}-{r.Points[1]}";
            int secs = m.RoundTick / m.Config.TickRate;
            return $"ROUND {r.Round}  ·  {secs / 60}:{secs % 60:00}";
        }

        /// <summary>The single biggest landed shot of a round (or the fight), for the between-rounds card.</summary>
        public static bool BiggestShot(IReadOnlyList<PunchEvent> events, int round, out PunchEvent best)
        {
            best = default;
            bool any = false;
            foreach (PunchEvent e in events)
            {
                if (e.Type != PunchEventType.Landed || (round > 0 && e.Round != round)) continue;
                if (!any || e.Value > best.Value) { best = e; any = true; }
            }
            return any;
        }

        /// <summary>A one-line description of a fighter's damage, worst first: "LEFT EYE SWELLING · RIGHT RIBS BRUISED".</summary>
        public static string Injuries(PunchFighter f)
        {
            var parts = new List<(float v, string s)>();
            void Add(float v, string what)
            {
                if (v < 0.25f) return;
                string how = v >= 0.75f ? (what.EndsWith("EYE") ? "SHUT" : what.EndsWith("RIBS") ? "CRACKED" : "CUT") :
                             v >= 0.5f ? (what.EndsWith("EYE") ? "CLOSING" : what.EndsWith("RIBS") ? "HURT" : "SWOLLEN") :
                             (what.EndsWith("EYE") ? "SWELLING" : what.EndsWith("RIBS") ? "BRUISED" : "MARKED");
                parts.Add((v, what + " " + how));
            }
            Add(f.Eye[0], "LEFT EYE"); Add(f.Eye[1], "RIGHT EYE");
            Add(f.Cheek[0], "LEFT CHEEK"); Add(f.Cheek[1], "RIGHT CHEEK");
            Add(f.Ribs[0], "LEFT RIBS"); Add(f.Ribs[1], "RIGHT RIBS");
            if (parts.Count == 0) return "NO REAL DAMAGE";
            parts.Sort((a, b) => b.v.CompareTo(a.v));
            var sb = new StringBuilder();
            for (int i = 0; i < parts.Count && i < 3; i++) sb.Append(i > 0 ? "  ·  " : "").Append(parts[i].s);
            return sb.ToString();
        }
    }
}
