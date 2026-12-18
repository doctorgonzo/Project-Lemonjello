using System;
using System.Collections.Generic;
using System.Text;

namespace Coachbots.Punch
{
    /// <summary>One thing the fighter says on the stool: the words on screen and the same words as phonemes for its voice.</summary>
    public struct CornerLine
    {
        public string Text, Phonemes;
        /// <summary>How urgent it is: the report leads with the worst news.</summary>
        public float Priority;
        public override string ToString() => Text;
    }

    /// <summary>One turn of the between-rounds talk.</summary>
    public struct CornerTurn
    {
        public bool Coach;
        public string Text;
    }

    /// <summary>
    /// The corner between rounds (phase 6), engine-free. The fighter sits down and reports how it is, built from the
    /// sim's real numbers (injuries, gas, the round's punches), then coach and fighter talk strategy by voice. The AI's
    /// message for that talk (DescribeBreak) carries the round, the report and the conversation so far; the plan agreed
    /// there rides into the next round (AgreedNote, which the in-round message repeats).
    /// </summary>
    public static class PunchCorner
    {
        public const int MaxReport = 3;
        public const int MaxTurns = 12;

        private const string LeftPh = "L EH1 F T", RightPh = "R AY1 T";

        private static string SideWord(int s) => s == 0 ? "left" : "right";
        private static string SidePh(int s) => s == 0 ? LeftPh : RightPh;
        private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        /// <summary>Every line the report can say (both sides of each), for the checks that every one can be spoken.</summary>
        public static IEnumerable<CornerLine> AllLines()
        {
            for (int s = 0; s < 2; s++)
            {
                yield return EyeShut(s); yield return EyeSwelling(s);
                yield return RibsBad(s); yield return RibsSore(s); yield return Cheek(s);
                yield return TheirEye(s); yield return TheirRibs(s);
            }
            yield return BothSore(0f);
            foreach (CornerLine l in Fixed) yield return l;
            foreach (PunchType t in Enum.GetValues(typeof(PunchType))) yield return KeepsFinding(t, 0f);
        }

        private static CornerLine L(string text, string ph, float priority) => new CornerLine { Text = text, Phonemes = ph, Priority = priority };

        private static CornerLine EyeShut(int s, float p = 0f) =>
            L($"My {SideWord(s)} eye's closing. I can't see them coming.", $"M AY {SidePh(s)} AY1 Z _ K L OW1 Z IH NG _ _ AY _ K AE1 N T _ S IY1 _ DH EH M _ K AH1 M IH NG", p);
        private static CornerLine EyeSwelling(int s, float p = 0f) =>
            L($"{Cap(SideWord(s))} eye's swelling up.", $"{SidePh(s)} AY1 Z _ S W EH1 L IH NG _ AH1 P", p);
        private static CornerLine RibsBad(int s, float p = 0f) =>
            L($"My {SideWord(s)} ribs are killing me. Can't get my breath.", $"M AY {SidePh(s)} R IH1 B Z _ AA R _ K IH1 L IH NG _ M IY _ _ K AE1 N T _ G EH T _ M AY _ B R EH1 TH", p);
        private static CornerLine RibsSore(int s, float p = 0f) =>
            L($"{Cap(SideWord(s))} side's sore.", $"{SidePh(s)} S AY1 D Z _ S AO1 R", p);
        private static CornerLine BothSore(float p) => L("Both sides are sore.", "B OW1 TH _ S AY1 D Z _ AA R _ S AO1 R", p);
        private static CornerLine Cheek(int s, float p = 0f) =>
            L($"{Cap(SideWord(s))} cheek's busted up.", $"{SidePh(s)} CH IY1 K S _ B AH1 S T IH D _ AH1 P", p);
        private static CornerLine TheirEye(int s, float p = 0f) =>
            L($"His {SideWord(s)} eye's going.", $"HH IH Z _ {SidePh(s)} AY1 Z _ G OW1 IH NG", p);
        private static CornerLine TheirRibs(int s, float p = 0f) =>
            L($"He winces when I hit his {SideWord(s)} side.", $"HH IY _ W IH1 N S IH Z _ W EH N _ AY _ HH IH1 T _ HH IH Z _ {SidePh(s)} S AY1 D", p);

        private static CornerLine KeepsFinding(PunchType t, float p) => t switch
        {
            PunchType.Jab => L("His jab keeps finding me.", "HH IH Z _ JH AE1 B _ K IY1 P S _ F AY1 N D IH NG _ M IY", p),
            PunchType.Cross => L("I keep eating that right hand.", "AY _ K IY1 P _ IY1 T IH NG _ DH AE T _ R AY1 T _ HH AE1 N D", p),
            PunchType.LeadHook => L("That left hook keeps landing.", "DH AE T _ L EH1 F T _ HH UH1 K _ K IY1 P S _ L AE1 N D IH NG", p),
            PunchType.RearHook => L("That right hook keeps landing.", "DH AE T _ R AY1 T _ HH UH1 K _ K IY1 P S _ L AE1 N D IH NG", p),
            PunchType.Uppercut => L("I don't see the uppercut coming.", "AY _ D OW1 N T _ S IY1 _ DH IY _ AH1 P ER K AH T _ K AH1 M IH NG", p),
            _ => L("He's killing me downstairs.", "HH IY Z _ K IH1 L IH NG _ M IY _ D AW1 N S T EH1 R Z", p),
        };

        // Built per call (a report is rare): a static table trips Unity 6's statics-cleanup rule.
        private static CornerLine[] Fixed => new[]
        {
            L("I'm gassed, coach.", "AY M _ G AE1 S T _ K OW1 CH", 0f),
            L("I'm getting tired.", "AY M _ G EH1 T IH NG _ T AY1 ER D", 0f),
            L("My legs are gone.", "M AY _ L EH1 G Z _ AA R _ G AO1 N", 0f),
            L("I'm hurt, but I'm OK.", "AY M _ HH ER1 T _ B AH T _ AY M _ OW K EY1", 0f),
            L("He put me down. I'm fine.", "HH IY _ P UH1 T _ M IY _ D AW1 N _ _ AY M _ F AY1 N", 0f),
            L("I put him down!", "AY _ P UH1 T _ HH IH M _ D AW1 N", 0f),
            L("I took that round.", "AY _ T UH1 K _ DH AE T _ R AW1 N D", 0f),
            L("He got that one.", "HH IY _ G AA1 T _ DH AE T _ W AH1 N", 0f),
            L("That round was close.", "DH AE T _ R AW1 N D _ W AH Z _ K L OW1 S", 0f),
            L("He's tiring.", "HH IY Z _ T AY1 ER IH NG", 0f),
            L("I'm landing clean.", "AY M _ L AE1 N D IH NG _ K L IY1 N", 0f),
            L("I can't land a thing.", "AY _ K AE1 N T _ L AE1 N D _ AH _ TH IH1 NG", 0f),
            L("I feel good, coach.", "AY _ F IY1 L _ G UH1 D _ K OW1 CH", 0f),
        };

        private static CornerLine Fix(int i, float p) { CornerLine l = Fixed[i]; l.Priority = p; return l; }

        /// <summary>
        /// What the fighter says when it sits down after <paramref name="round"/>: the worst news first, at most
        /// <see cref="MaxReport"/> lines, every one read from the fight's real numbers.
        /// </summary>
        public static List<CornerLine> Report(PunchMatch m, int fighter, int round)
        {
            PunchFighter f = m.Fighters[fighter], o = m.Fighters[1 - fighter];
            PunchConfig c = m.Config;
            var all = new List<CornerLine>();
            for (int s = 0; s < 2; s++)
            {
                if (f.Eye[s] >= 0.55f) all.Add(EyeShut(s, 90f + f.Eye[s] * 10f));
                else if (f.Eye[s] >= 0.3f) all.Add(EyeSwelling(s, 55f + f.Eye[s] * 10f));
                if (f.Ribs[s] >= 0.5f) all.Add(RibsBad(s, 85f + f.Ribs[s] * 10f));
                else if (f.Ribs[s] >= 0.25f && !(f.Ribs[1 - s] >= 0.25f && f.Ribs[1 - s] < 0.5f)) all.Add(RibsSore(s, 50f + f.Ribs[s] * 10f));
                if (f.Cheek[s] >= 0.5f) all.Add(Cheek(s, 45f + f.Cheek[s] * 10f));
                if (o.Eye[s] >= 0.4f) all.Add(TheirEye(s, 40f + o.Eye[s] * 10f));
                if (o.Ribs[s] >= 0.4f) all.Add(TheirRibs(s, 38f + o.Ribs[s] * 10f));
            }
            if (f.Ribs[0] >= 0.25f && f.Ribs[0] < 0.5f && f.Ribs[1] >= 0.25f && f.Ribs[1] < 0.5f) all.Add(BothSore(52f + (f.Ribs[0] + f.Ribs[1]) * 5f));
            float gas = f.Stamina / c.MaxStamina, health = f.Health / c.MaxHealth;
            if (gas < 0.3f) all.Add(Fix(0, 88f));
            else if (gas < 0.55f) all.Add(Fix(1, 48f));
            if (health < 0.35f) all.Add(Fix(2, 92f));
            else if (health < 0.6f) all.Add(Fix(3, 52f));

            FighterLine[] lines = PunchReport.Lines(m.Events, round);
            FighterLine mine = lines[fighter];
            if (lines[1 - fighter].KnockdownsScored > 0) all.Add(Fix(4, 95f));
            if (mine.KnockdownsScored > 0) all.Add(Fix(5, 80f));
            if (o.Stamina / c.MaxStamina < 0.35f) all.Add(Fix(9, 42f));
            if (mine.Thrown >= 15 && mine.Accuracy >= 0.4f) all.Add(Fix(10, 30f));
            else if (mine.Thrown >= 15 && mine.Accuracy < 0.18f) all.Add(Fix(11, 46f));

            // The punch that hurt most often: what the opponent landed on this fighter this round.
            var landedOnMe = new int[7];
            foreach (PunchEvent e in m.Events)
                if (e.Round == round && e.Type == PunchEventType.Landed && e.Fighter == 1 - fighter) landedOnMe[(int)e.Punch]++;
            int bodyLanded = landedOnMe[(int)PunchType.LeadBodyHook] + landedOnMe[(int)PunchType.RearBodyHook];
            int worst = 0;
            for (int t = 1; t < 5; t++) if (landedOnMe[t] > landedOnMe[worst]) worst = t;
            if (bodyLanded >= 5 && bodyLanded >= landedOnMe[worst]) all.Add(KeepsFinding(PunchType.LeadBodyHook, 60f + bodyLanded));
            else if (landedOnMe[worst] >= 4) all.Add(KeepsFinding((PunchType)worst, 58f + landedOnMe[worst]));

            // How the round went: always said, after the news that matters most.
            if (m.RoundScores.Count >= round && round > 0)
            {
                int[] card = m.RoundScores[round - 1];
                int me = card[fighter], them = card[1 - fighter];
                all.Add(Fix(me > them ? 6 : me < them ? 7 : 8, 35f));
            }
            all.Sort((a, b) => b.Priority.CompareTo(a.Priority));
            var report = new List<CornerLine>();
            var seen = new HashSet<string>();
            foreach (CornerLine l in all)
            {
                if (report.Count >= MaxReport) break;
                if (seen.Add(l.Text)) report.Add(l);
            }
            if (report.Count == 0 || (report.Count == 1 && report[0].Priority <= 35f)) report.Insert(0, Fix(12, 20f));
            if (report.Count > MaxReport) report.RemoveAt(report.Count - 1);
            return report;
        }

        // ------------------------------------------------------------ the AI's message

        public const int MaxWords = PunchVoice.MaxWords;

        /// <summary>
        /// What the between-rounds AI reads: the fight so far (score, this round's numbers, both fighters' state), the
        /// fighter's report, the talk so far this break, and the coach's latest words.
        /// </summary>
        public static string DescribeBreak(PunchMatch m, int fighter, IReadOnlyList<CornerLine> report, IReadOnlyList<CornerTurn> talk, string words)
        {
            PunchFighter f = m.Fighters[fighter], o = m.Fighters[1 - fighter];
            PunchConfig c = m.Config;
            int round = m.Round;
            var sb = new StringBuilder();
            if (m.Tick == 0 && m.Phase == PunchPhase.Fighting) return DescribePreFight(m, fighter, talk, words);
            sb.Append($"Between rounds {round} and {round + 1} of {m.RoundsTotal}. You're on your stool in the corner.\n");
            sb.Append(Scouting(o));
            int us = 0, them = 0;
            foreach (int[] card in m.RoundScores) { us += card[fighter]; them += card[1 - fighter]; }
            if (m.RoundScores.Count > 0)
            {
                int[] last = m.RoundScores[m.RoundScores.Count - 1];
                sb.Append($"Judges: last round {last[fighter]}-{last[1 - fighter]}, total {us}-{them} ({(us > them ? "you're ahead" : us < them ? "you're behind" : "level")}).\n");
            }
            FighterLine[] lines = PunchReport.Lines(m.Events, round);
            FighterLine me = lines[fighter], opp = lines[1 - fighter];
            sb.Append($"Last round you landed {me.Landed} of {me.Thrown} ({me.HeadLanded} head, {me.BodyLanded} body); he landed {opp.Landed} of {opp.Thrown} ({opp.HeadLanded} head, {opp.BodyLanded} body).\n");
            sb.Append($"You: health {Pct(f.Health / c.MaxHealth)}, gas {Pct(f.Stamina / c.MaxStamina)}");
            sb.Append($", left eye {Pct(f.Eye[0])} shut, right eye {Pct(f.Eye[1])} shut, ribs left {Pct(f.Ribs[0])} right {Pct(f.Ribs[1])} hurt.\n");
            sb.Append($"Opponent: health {Pct(o.Health / c.MaxHealth)}, gas {Pct(o.Stamina / c.MaxStamina)}");
            sb.Append($", left eye {Pct(o.Eye[0])}, right eye {Pct(o.Eye[1])}, ribs left {Pct(o.Ribs[0])} right {Pct(o.Ribs[1])}. His corner's plan last round: {PunchReport.OrdersCard(o.Orders).ToLowerInvariant()}.\n");
            PunchOrders p = f.PendingOrders ?? f.Orders;
            sb.Append($"Plan for next round so far: {PlanJson(p)}\n");
            if (report != null && report.Count > 0)
            {
                sb.Append("\nWhen you sat down you told the coach: \"");
                for (int i = 0; i < report.Count; i++) sb.Append(i > 0 ? " " : "").Append(report[i].Text);
                sb.Append("\"\n");
            }
            if (talk != null && talk.Count > 0)
            {
                sb.Append("\nThe talk so far:\n");
                int from = Math.Max(0, talk.Count - MaxTurns);
                for (int i = from; i < talk.Count; i++) sb.Append(talk[i].Coach ? "Coach: " : "You: ").Append(Clean(talk[i].Text)).Append('\n');
            }
            sb.Append($"\nThe coach says: \"{Clean(words)}\"");
            return sb.ToString();
        }

        /// <summary>
        /// Before the first bell (phase 7): in the corner with the coach, the fight ahead. Nothing has happened yet, so
        /// it's the scouting report, the plan so far and the talk.
        /// </summary>
        public static string DescribePreFight(PunchMatch m, int fighter, IReadOnlyList<CornerTurn> talk, string words)
        {
            PunchFighter f = m.Fighters[fighter], o = m.Fighters[1 - fighter];
            var sb = new StringBuilder();
            sb.Append($"Before the first bell of a {m.RoundsTotal}-round {(m.Title ? "title fight" : "fight")}. You're in your corner with the coach, fresh. Nothing has happened yet.\n");
            sb.Append(Scouting(o));
            sb.Append($"Plan for round 1 so far: {PlanJson(f.PendingOrders ?? f.Orders)}\n");
            if (talk != null && talk.Count > 0)
            {
                sb.Append("\nThe talk so far:\n");
                int from = Math.Max(0, talk.Count - MaxTurns);
                for (int i = from; i < talk.Count; i++) sb.Append(talk[i].Coach ? "Coach: " : "You: ").Append(Clean(talk[i].Text)).Append('\n');
            }
            sb.Append($"\nThe coach says: \"{Clean(words)}\"");
            return sb.ToString();
        }

        /// <summary>What you know about the opponent (a ladder fighter's scouting report; nothing for an ordinary rival).</summary>
        public static string Scouting(PunchFighter o)
        {
            PunchStyle s = o.Style;
            if (s == null || s.Id == "standard") return "";
            var sb = new StringBuilder($"The opponent is {TitleCase(s.Name)}. Scouting: {s.Scouting}");
            if (s.Southpaw) sb.Append(" He's a southpaw (left hand is his power).");
            if (s.Power > 1.2f) sb.Append(" He hits very hard.");
            if (s.Tell > 1.2f) sb.Append(" His big shots are slow and easy to see coming.");
            if (s.Mirror) sb.Append(" He copies whatever plan you used the round before.");
            return sb.Append('\n').ToString();
        }

        private static string TitleCase(string upper)
        {
            var sb = new StringBuilder(upper.Length);
            bool start = true;
            foreach (char ch in upper) { sb.Append(start ? ch : char.ToLowerInvariant(ch)); start = ch == ' '; }
            return sb.ToString();
        }

        /// <summary>The plan as the AI's wire JSON.</summary>
        public static string PlanJson(PunchOrders p) =>
            $"{{\"guard\": \"{PunchVoice.Wire(p.Guard)}\", \"aggression\": \"{PunchVoice.Wire(p.Aggression)}\", \"target\": \"{PunchVoice.Wire(p.Target)}\", " +
            $"\"range\": \"{PunchVoice.Wire(p.Range)}\", \"tempo\": \"{PunchVoice.Wire(p.Tempo)}\", \"focus\": \"{PunchVoice.Wire(p.Focus)}\", \"head\": \"{PunchVoice.Wire(p.Head)}\", \"combo\": \"{PunchVoice.Wire(p.Combo)}\", \"pattern\": \"{PunchVoice.PatternWire(p.Pattern)}\", " +
            $"\"dirty\": \"{PunchVoice.Wire(p.Dirty)}\", \"foul\": \"{PunchVoice.Wire(p.Foul)}\", \"showboat\": \"{(p.Showboat ? "on" : "off")}\", \"getUpAt\": {p.GetUpAtCount}}}";

        private static string Clean(string w)
        {
            w = (w ?? "").Trim().Replace('"', '\'').Replace('\n', ' ');
            return w.Length > MaxWords ? w.Substring(0, MaxWords) : w;
        }

        private static string Pct(float v) => $"{(int)Math.Round(Math.Clamp(v, 0f, 1f) * 100f)}%";

        /// <summary>
        /// The game plan agreed in the corner, in a line the in-round AI reads (so "like we said" means something). Null
        /// when nothing was said.
        /// </summary>
        public static string AgreedNote(IReadOnlyList<CornerTurn> talk, PunchOrders agreed)
        {
            if (talk == null || talk.Count == 0) return null;
            var sb = new StringBuilder("In the corner before this round you agreed: ");
            int from = Math.Max(0, talk.Count - 4);
            for (int i = from; i < talk.Count; i++) sb.Append(talk[i].Coach ? "coach: \"" : "you: \"").Append(Clean(talk[i].Text)).Append("\" ");
            sb.Append("→ ").Append(PlanJson(agreed));
            string s = sb.ToString();
            return s.Length > 900 ? s.Substring(s.Length - 900) : s;
        }
    }
}
