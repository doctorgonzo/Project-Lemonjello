using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Audio;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch!'s opponents (phase 7), engine-free. The design's promise: each opponent on the ladder needs *different*
    /// advice. Checked by playing many fights per opponent with the ordinary plan and with that opponent's answer, and
    /// by checking no single plan answers them all. Also: the barks are speakable and follow the plan, the mirror copies
    /// your last round, the switch-hitter changes every round. `SimRunner punch-scout [fights]` prints the whole matrix
    /// (every opponent against a spread of plans) for tuning.
    /// </summary>
    internal static class PunchOpponentChecks
    {
        /// <summary>80 was too few: an ordinary rival measured anywhere from 16% to 34%.</summary>
        public const int Fights = 800;

        private static PunchOrders O(Guard g = Guard.Normal, Aggression a = Aggression.Steady, Target t = Target.Mixed, RangePref r = RangePref.Mid, Tempo te = Tempo.Normal, Focus f = Focus.None) =>
            new PunchOrders { Guard = g, Aggression = a, Target = t, Range = r, Tempo = te, Focus = f };

        /// <summary>Candidate plans for the scout's matrix.</summary>
        public static readonly (string name, Func<int, PunchOrders> plan)[] Plans =
        {
            ("default", _ => O()),
            ("guard high", _ => O(Guard.High)),
            ("guard low", _ => O(Guard.Low)),
            ("low + outside", _ => O(Guard.Low, r: RangePref.Outside)),
            ("body", _ => O(t: Target.Body)),
            ("body pressure inside", _ => O(a: Aggression.Pressure, t: Target.Body, r: RangePref.Inside)),
            ("head", _ => O(t: Target.Head)),
            ("pressure", _ => O(a: Aggression.Pressure)),
            ("pressure busy", _ => O(a: Aggression.Pressure, te: Tempo.Busy)),
            ("patient", _ => O(a: Aggression.Patient)),
            ("outside jab", _ => O(r: RangePref.Outside, f: Focus.WorkJab)),
            ("inside", _ => O(r: RangePref.Inside)),
            ("counter right", _ => O(f: Focus.CounterRight)),
            ("high + counter", _ => O(Guard.High, f: Focus.CounterRight)),
            ("circle left", _ => O(f: Focus.CircleLeft)),
            ("circle right", _ => O(f: Focus.CircleRight)),
            ("slow", _ => O(te: Tempo.Slow)),
            ("busy", _ => O(te: Tempo.Busy)),
        };

        /// <summary>One fight: your fighter (ordinary) on <paramref name="yours"/> (by round) against a ladder opponent and its corner. 1 win, 0.5 draw, 0 loss.</summary>
        /// <param name="tellRef">A coach who yells at the ref when his fighter is fouled (phase 10): part of the right advice against a dirty rival.</param>
        public static float Fight(PunchStyle opp, Func<int, PunchOrders> yours, int seed, bool title = false, Action<PunchMatch> watch = null, bool tellRef = false)
        {
            int told = -1, sense = 0;
            var corner = new PunchCpuCorner(1, opp, seed);
            var m = new PunchMatch(Tune.Config(), seed, yours(1), new PunchOrders(), title, "YOU", opp.Name, null, opp);
            m.GiveOrders(1, corner.PlanFor(m, 1, out _), out _);
            while (!m.IsOver)
            {
                if (m.Phase == PunchPhase.Fighting)
                {
                    corner.During(m, out _);
                    if (tellRef) told = TellRef(m, told);
                    if (RingSense) sense = Sense(m, yours(m.Round), sense);
                    m.Step(); watch?.Invoke(m); continue;
                }
                m.GiveOrders(0, yours(m.Round + 1), out _);
                m.GiveOrders(1, corner.PlanFor(m, m.Round + 1, out _), out _);
                m.StartNextRound();
            }
            return m.Result.Winner == 0 ? 1f : m.Result.Winner < 0 ? 0.5f : 0f;
        }

        /// <summary>
        /// What any coach shouts without thinking, as the computer's corner does: "tie him up" when his man is stunned,
        /// "finish him" when the other is, and back to the plan after. 0 = the plan, 1 = saving, 2 = finishing.
        /// </summary>
        public static bool RingSense = Environment.GetEnvironmentVariable("PUNCH_SENSE") != "0";
        private static int Sense(PunchMatch m, PunchOrders plan, int state)
        {
            PunchFighter me = m.Fighters[0], them = m.Fighters[1];
            if (me.Down || them.Down) return state;
            int want = me.Stunned ? 1 : them.Stunned ? 2 : 0;
            if (want == state) return state;
            PunchOrders o = plan.Clone();
            if (want == 1) { o.Focus = Focus.ClinchWhenHurt; o.Guard = Guard.High; if (o.Aggression > Aggression.Patient) o.Aggression = Aggression.Survive; }
            else if (want == 2) { o.Focus = Focus.GoForKO; if (o.Aggression < Aggression.Pressure) o.Aggression = Aggression.Pressure; }
            return m.GiveOrders(0, o, out _) ? want : state; // the cooldown may hold it: try again next tick
        }

        private static int TellRef(PunchMatch m, int told)
        {
            PunchFighter them = m.Fighters[1];
            FoulKind foul = FoulKind.None;
            int at = -1;
            for (int k = 1; k <= (int)FoulKind.Late; k++) if (them.LastFoulTick[k] > at) { at = them.LastFoulTick[k]; foul = (FoulKind)k; }
            if (foul == FoulKind.None || at <= told || m.Tick - at > m.Config.TickRate) return told;
            PunchOrders o = (m.Fighters[0].PendingOrders ?? m.Fighters[0].Orders).Clone();
            o.Complain = foul;
            return m.GiveOrders(0, o, out _) ? at : told;
        }

        public static float Score(PunchStyle opp, Func<int, PunchOrders> yours, int fights, bool title = false, bool tellRef = false)
        {
            float s = 0f;
            s = Enumerable.Range(1, fights).AsParallel().Select(seed => Fight(opp, yours, seed * 7919 + 13, title, null, tellRef)).Sum();
            return s / fights;
        }

        /// <summary>`SimRunner punch-scout [fights]`: every opponent against every candidate plan.</summary>
        public static int Scout(string[] args)
        {
            int n = args.Length > 1 && int.TryParse(args[1], out int k) ? k : 60;
            var opps = new List<PunchStyle> { PunchStyle.Standard };
            opps.AddRange(Tune.Styles(PunchOpponents.Ladder()));
            bool tune = args[0] == "punch-tune"; // only the default plan and each opponent's answer
            if (args.Length > 2) opps = opps.Where(o => args[2].Split(',').Contains(o.Id)).ToList();
            Console.Write("plan".PadRight(24));
            foreach (PunchStyle o in opps) Console.Write(o.Id.PadLeft(10));
            Console.WriteLine();
            foreach ((string name, Func<int, PunchOrders> plan) in (tune ? Plans.Take(1) : Plans).Concat(Answers().Select(a => ("ANSWER " + a.id, a.plan))))
            {
                Console.Write(name.PadRight(24));
                foreach (PunchStyle o in opps) Console.Write($"{Score(o, plan, n, o.Mirror, tune && name == "ANSWER " + o.Id && o.Dirty != DirtyLevel.Clean) * 100f,9:0}%");
                Console.WriteLine();
            }
            return 0;
        }

        /// <summary>
        /// `SimRunner punch-search ID [fights] Field=a,b,c Field=...`: every combination of those numbers for one ladder
        /// fighter, with how the ordinary plan and his answer do against each. "ok" rows meet the ladder check.
        /// </summary>
        public static int Search(string[] args)
        {
            string id = args[1];
            int n = int.Parse(args[2]);
            var grid = args.Skip(3).Select(a => a.Split('=')).Select(kv => (field: typeof(PunchStyle).GetField(kv[0]) ?? throw new ArgumentException(kv[0]), values: kv[1].Split(','))).ToList();
            float standard = Score(PunchStyle.Standard, _ => O(), n);
            Func<int, PunchOrders> answer = Answers().First(x => x.id == id).plan;
            var combos = new List<string[]> { new string[0] };
            foreach (var g in grid) combos = combos.SelectMany(c => g.values.Select(v => c.Append(v).ToArray())).ToList();
            Console.WriteLine($"standard {standard:P0}: plain must be <= {standard - 0.1f:P0}, answer >= 50% and >= plain + 20");
            var rows = new List<(string what, float plain, float ans)>();
            foreach (string[] c in combos)
            {
                PunchStyle o = Tune.Styles(PunchOpponents.Ladder()).First(x => x.Id == id);
                for (int i = 0; i < grid.Count; i++) grid[i].field.SetValue(o, Convert.ChangeType(c[i], grid[i].field.FieldType, System.Globalization.CultureInfo.InvariantCulture));
                float plain = Score(o, _ => O(), n, o.Mirror), ans = Score(o, answer, n, o.Mirror, o.Dirty != DirtyLevel.Clean);
                rows.Add((string.Join(" ", c.Select((v, i) => $"{id}.{grid[i].field.Name}={v}")), plain, ans));
            }
            foreach (var r in rows.OrderByDescending(r => (r.plain <= standard - 0.1f && r.ans >= 0.5f && r.ans >= r.plain + 0.2f ? 10f : 0f) + r.ans - r.plain).Take(14))
                Console.WriteLine($"{(r.plain <= standard - 0.1f && r.ans >= 0.5f && r.ans >= r.plain + 0.2f ? "ok" : "  ")}  plain {r.plain,4:P0}  answer {r.ans,4:P0}   {r.what}");
            return 0;
        }

        /// <summary>The advice each opponent needs (what a good coach would say), by round.</summary>
        public static List<(string id, Func<int, PunchOrders> plan)> Answers() => new List<(string, Func<int, PunchOrders>)>
        {
            // The counterpuncher can't slip a body shot, so he never gets his counter.
            ("marrow", _ => O(a: Aggression.Pressure, t: Target.Body, r: RangePref.Inside)),
            // The body-snatcher: elbows in, and keep him at the end of the jab.
            ("kettle", _ => O(Guard.Low, r: RangePref.Outside)),
            // The giant: hands up and catch the haymaker on the gloves (phase 9), then fire back.
            ("tull", _ => O(Guard.High, f: Focus.Parry)),
            // The southpaw: circle left, away from his power hand.
            ("duarte", _ => O(f: Focus.CircleLeft)),
            // The switch-hitter: read him again each round (his plan for round r is known after you've seen it).
            ("sato", r => SatoAnswer(r)),
            // The mirror: keep changing, each round's plan beating the one he's about to copy.
            ("echo", r => EchoAnswer(r)),
        };

        private static PunchOrders SatoAnswer(int round) => ((round - 1) % 5) switch
        {
            0 => O(Guard.Low, r: RangePref.Outside),                              // vs body pressure inside
            1 => O(a: Aggression.Pressure, t: Target.Body, r: RangePref.Inside),  // vs the counterpuncher
            2 => O(Guard.High, a: Aggression.Pressure, r: RangePref.Inside),      // vs the outside jabber: get inside
            3 => O(Guard.High, f: Focus.CounterRight),                            // vs all-out head hunting
            _ => O(a: Aggression.Pressure, t: Target.Head, r: RangePref.Inside),
        };

        private static PunchOrders EchoAnswer(int round) => ((round - 1) % 3) switch
        {
            0 => O(Guard.High, f: Focus.CounterRight),
            1 => O(a: Aggression.Pressure, t: Target.Body, r: RangePref.Inside),  // his copy counters: go to the body
            _ => O(Guard.Low, r: RangePref.Outside),                              // his copy works the body: elbows in, stay long
        };

        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine();
            Console.WriteLine("=== Punch!: opponents and their corners ===");
            List<PunchStyle> ladder = Tune.Styles(PunchOpponents.Ladder());
            var answers = Answers().ToDictionary(a => a.id, a => a.plan);
            float standard = Score(PunchStyle.Standard, _ => O(), Fights);
            var scores = new Dictionary<string, (float plain, float answer)>();
            foreach (PunchStyle o in ladder)
            {
                float plain = Score(o, _ => O(), Fights, o.Mirror), answer = Score(o, answers[o.Id], Fights, o.Mirror, o.Dirty != DirtyLevel.Clean);
                scores[o.Id] = (plain, answer);
                check($"{o.Name}: the ordinary plan struggles ({plain:P0}, vs an ordinary rival {standard:P0}) and the right advice turns it ({answer:P0})",
                    plain <= standard - 0.1f && answer >= plain + 0.2f && answer >= 0.5f);
            }
            // No one answer for everyone: each opponent's answer does worse against at least half the others than their own.
            int general = 0;
            string worst = "";
            foreach ((string id, Func<int, PunchOrders> plan) in Answers())
            {
                int beaten = 0;
                foreach (PunchStyle o in ladder)
                    if (o.Id != id && Score(o, plan, Fights / 2, o.Mirror) < scores[o.Id].answer - 0.1f) beaten++;
                if (beaten < (ladder.Count - 1) / 2) { general++; worst = id; }
            }
            check($"no one plan answers the whole ladder{(general > 0 ? " (" + worst + "'s answer works too widely)" : "")}", general == 0);

            // The barks: speakable, and they follow the plan.
            var bad = new List<string>();
            foreach ((string _, Func<int, PunchOrders> plan) in Plans)
            {
                CornerLine b = PunchCpuCorner.Bark(plan(1));
                try { Speech.Check(b.Phonemes); } catch (FormatException e) { bad.Add(e.Message); }
            }
            check($"every bark can be spoken{(bad.Count > 0 ? ": " + bad[0] : "")}", bad.Count == 0);
            check("the barks tell the plan (body, counters, tie him up)",
                PunchCpuCorner.Bark(O(t: Target.Body)).Text == "Go to the body!" && PunchCpuCorner.Bark(O(f: Focus.CounterRight)).Text.Contains("right")
                && PunchCpuCorner.Bark(O(f: Focus.ClinchWhenHurt)).Text == "Tie him up!");

            // The mirror fights your last round's plan back at you.
            PunchStyle echo = ladder.First(s => s.Mirror);
            var ec = new PunchCpuCorner(1, echo, 5);
            var em = new PunchMatch(new PunchConfig(), 5, O(t: Target.Body, f: Focus.WorkJab), new PunchOrders(), true, "YOU", echo.Name, null, echo);
            while (em.Phase == PunchPhase.Fighting) { ec.During(em, out _); em.Step(); }
            em.GiveOrders(0, O(Guard.High), out _); // what you'll do next round doesn't leak to him
            PunchOrders copied = ec.PlanFor(em, 2, out _);
            check($"the mirror copies your last round's plan, not your next ({copied})", copied.Target == Target.Body && copied.Focus == Focus.WorkJab && copied.Guard == Guard.Normal);

            // A stun's orders end with the stun: the body puncher goes back to the body (2026-12-18), and so does the mirror to his copy.
            foreach (PunchStyle s in new[] { ladder.First(x => x.Id == "kettle"), echo })
            {
                var kc = new PunchCpuCorner(1, s, 9);
                var km = new PunchMatch(new PunchConfig(), 9, O(), O(), false, "YOU", s.Name, null, s);
                PunchOrders plan = kc.PlanFor(km, 1, out _);
                km.GiveOrders(1, plan, out _);
                bool panicked = false, returned = false;
                string said = "";
                int cleared = -1;
                for (int i = 0; i < 1500 && !returned && km.Phase == PunchPhase.Fighting; i++)
                {
                    if (i == 200) km.Fighters[1].StunTicks = 90; // hurt
                    PunchOrders o = kc.During(km, out CornerLine b);
                    if (o != null && o.Focus == Focus.ClinchWhenHurt && o.Guard == Guard.High && i >= 200 && !panicked) panicked = true;
                    else if (o != null && panicked && b.Text == "Back to work!") { returned = o.SamePlan(plan); said = b.Text; cleared = i; }
                    km.Step();
                }
                check($"{s.Name}: after a stun his corner calls him back to the round's plan (\"{said}\", {(cleared - 200) / 60f:0.0} s after it)", panicked && returned);
            }

            // Circling takes the sting out of the rear hand, more so going away from it (2026-12-18).
            float Rear(Focus f)
            {
                double sum = 0; int n = 0;
                for (int seed = 1; seed <= 60; seed++)
                {
                    var m = new PunchMatch(new PunchConfig(), seed, O(f: f), O(), false);
                    m.RunToEnd();
                    foreach (PunchEvent e in m.Events) if (e.Type == PunchEventType.Landed && e.Fighter == 1 && e.Punch == PunchType.Cross) { sum += e.Value; n++; }
                }
                return (float)(sum / Math.Max(1, n));
            }
            float stand = Rear(Focus.None), into = Rear(Focus.CircleLeft), away = Rear(Focus.CircleRight);
            check($"circling makes the other man's cross land lighter ({stand:0.00} standing, {into:0.00} circling into it, {away:0.00} away from it)", away < into && into < stand);

            // The switch-hitter changes every round; the ordinary opponents keep their game.
            PunchStyle sato = ladder.First(s => s.Id == "sato");
            var sc = new PunchCpuCorner(1, sato, 3);
            var sm = new PunchMatch(new PunchConfig(), 3, O(), O(), false, "YOU", sato.Name, null, sato);
            var seen = new HashSet<string>();
            for (int r = 1; r <= 3; r++) seen.Add(sc.PlanFor(sm, r, out _).ToString());
            check($"the switch-hitter has a new plan every round ({seen.Count} of 3)", seen.Count == 3);

            // Styles change the body, measurably.
            check("the giant hits harder and telegraphs it; the southpaw's punches come from the other hand",
                Thrown(ladder.First(s => s.Id == "tull"), out float tullWind, out _) > 0 && Thrown(PunchStyle.Standard, out float stdWind, out _) > 0 && tullWind > stdWind * 1.3f
                && SidesHit(ladder.First(s => s.Id == "duarte")) != SidesHit(PunchStyle.Standard));
        }

        /// <summary>Average wind-up of fighter 1's punches in a few fights.</summary>
        private static int Thrown(PunchStyle s, out float avgWindUp, out int n)
        {
            long ticks = 0; n = 0;
            for (int seed = 1; seed <= 5; seed++)
            {
                var m = new PunchMatch(new PunchConfig(), seed, O(), O(), false, "A", "B", null, s);
                m.RunToEnd();
                ticks += m.Fighters[1].Stats.WindUpTicks; n += m.Fighters[1].Stats.WindUps;
            }
            avgWindUp = n > 0 ? (float)ticks / n : 0f;
            return n;
        }

        /// <summary>Which side fighter 1's lead hooks land on (the side of fighter 0 they hit).</summary>
        private static Side SidesHit(PunchStyle s)
        {
            var m = new PunchMatch(new PunchConfig(), 9, O(), O(), false, "A", "B", null, s);
            m.RunToEnd();
            int left = 0, right = 0;
            foreach (PunchEvent e in m.Events)
                if (e.Type == PunchEventType.Landed && e.Fighter == 1 && e.Punch == PunchType.LeadHook) { if (e.Side == Side.Left) left++; else right++; }
            return left > right ? Side.Left : Side.Right;
        }
    }
}
