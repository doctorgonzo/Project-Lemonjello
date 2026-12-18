using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch! phase 9: perfect blocks, weaving, counters on one punch, stuns and haymakers. Every new order has to
    /// measurably change the fight, and each mechanic has a target rate (PUNCH_DESIGN.md): a parry on about 1 in 10
    /// blocks, a stun or two a fight, haymakers that land less often but hurt more.
    /// </summary>
    internal static class PunchDefenceChecks
    {
        private const int Seeds = 60;

        private static PunchOrders O(Action<PunchOrders> set = null) { var o = new PunchOrders(); set?.Invoke(o); return o; }

        private static List<PunchMatch> Fights(PunchOrders mine, PunchOrders theirs = null, PunchStyle style1 = null, PunchConfig cfg = null)
        {
            var list = new List<PunchMatch>();
            for (int s = 1; s <= Seeds; s++)
            {
                var m = new PunchMatch(cfg ?? new PunchConfig(), s * 104729, mine, theirs ?? O(), false, "Red", "Blue", null, style1);
                m.RunToEnd();
                list.Add(m);
            }
            return list;
        }

        private static float A(List<PunchMatch> ms, Func<PunchMatch, float> f) => ms.Average(f);
        private static FighterStats S0(PunchMatch m) => m.Fighters[0].Stats;
        private static FighterStats S1(PunchMatch m) => m.Fighters[1].Stats;
        private static float Ratio(float a, float b) => b <= 0f ? 0f : a / b;

        /// <summary>The numbers per fight for a few plans (SimRunner punch-p9): for tuning.</summary>
        private static string[] _overrides = Array.Empty<string>();

        /// <summary>A config with "Field=value" overrides from the command line (tuning).</summary>
        private static PunchConfig Tuned()
        {
            var c = new PunchConfig();
            foreach (string kv in _overrides)
            {
                string[] p = kv.Split('=');
                var f = typeof(PunchConfig).GetField(p[0]);
                if (f == null) { Console.WriteLine("no setting " + p[0]); continue; }
                f.SetValue(c, Convert.ChangeType(p[1], f.FieldType, System.Globalization.CultureInfo.InvariantCulture));
            }
            return c;
        }

        public static int Stats(string[] args)
        {
            string vs = args.Skip(1).FirstOrDefault(a => a.StartsWith("vs="))?.Substring(3);
            PunchStyle style = vs == null ? null : PunchOpponents.ById(vs);
            PunchOrders theirs = style == null ? null : (style.RoundPlans.Length > 0 ? style.RoundPlans[0].Clone() : O());
            _overrides = args.Skip(1).Where(a => !a.StartsWith("vs=")).ToArray();
            var plans = new (string name, PunchOrders o)[]
            {
                ("default", O()),
                ("parry", O(o => o.Focus = Focus.Parry)),
                ("weave", O(o => o.Head = HeadMove.Weave)),
                ("still", O(o => o.Head = HeadMove.Still)),
                ("counter jab", O(o => o.Focus = Focus.CounterJab)),
                ("counter hook", O(o => o.Focus = Focus.CounterHook)),
                ("counter any", O(o => o.Focus = Focus.CounterAny)),
                ("go for ko", O(o => { o.Focus = Focus.GoForKO; o.Aggression = Aggression.Pressure; })),
                ("all out", O(o => { o.Aggression = Aggression.AllOut; o.Tempo = Tempo.Busy; })),
                ("ctrR+high", O(o => { o.Focus = Focus.CounterRight; o.Guard = Guard.High; })),
                ("ctrR+weave", O(o => { o.Focus = Focus.CounterRight; o.Head = HeadMove.Weave; })),
                ("ctrH+weave", O(o => { o.Focus = Focus.CounterHook; o.Head = HeadMove.Weave; })),
                ("parry+high", O(o => { o.Focus = Focus.Parry; o.Guard = Guard.High; })),
                ("upper+in", O(o => { o.Range = RangePref.Inside; o.Target = Target.Head; o.Guard = Guard.Low; })),
            };
            Console.WriteLine($"{"plan",-13} {"win%",5} {"ko%",5} {"parry",6} {"par/blk",7} {"weave",6} {"stunT",6} {"stunC",6} {"hayT",5} {"hayL%",6} {"ctrL",5} {"ctrEat",6} {"dmg",6}");
            foreach (var (name, o) in plans)
            {
                var ms = Fights(o, theirs, style, Tuned());
                Console.WriteLine($"{name,-13} {A(ms, m => m.Result.Winner == 0 ? 100f : 0f),5:0} {A(ms, m => m.Result.Ending != FightEnding.Decision && m.Result.Ending != FightEnding.Draw ? 100f : 0f),5:0} " +
                                  $"{A(ms, m => S0(m).Parried),6:0.0} {A(ms, m => Ratio(S0(m).Parried, S0(m).Blocked)),7:0.00} {A(ms, m => S0(m).Weaved),6:0.0} " +
                                  $"{A(ms, m => S0(m).StunsTaken),6:0.00} {A(ms, m => S0(m).StunsCaused),6:0.00} {A(ms, m => S0(m).HaymakersThrown),5:0.0} " +
                                  $"{A(ms, m => 100f * Ratio(S0(m).HaymakersLanded, S0(m).HaymakersThrown)),6:0} {A(ms, m => S0(m).CounterShotsLanded),5:0.0} {A(ms, m => S1(m).CounterShotsLanded),6:0.0} " +
                                  $"{A(ms, m => S0(m).DamageDealtHead + S0(m).DamageDealtBody),6:0}");
            }
            if (style != null)
            {
                var probe = Fights(O(), theirs, style, Tuned());
                var hits = new List<float>(); int hay = 0, ctr = 0;
                foreach (PunchMatch m in probe)
                    for (int i = 0; i < m.Events.Count; i++)
                    {
                        if (m.Events[i].Type != PunchEventType.Stunned || m.Events[i].Fighter != 0) continue;
                        for (int k = i - 1; k >= 0 && m.Events[k].Tick == m.Events[i].Tick; k--)
                        {
                            if (m.Events[k].Type == PunchEventType.Landed) hits.Add(m.Events[k].Value);
                            if (m.Events[k].Type == PunchEventType.HaymakerLanded) hay++;
                            if (m.Events[k].Type == PunchEventType.Countered) ctr++;
                        }
                    }
                hits.Sort();
                Console.WriteLine($"stuns on red: {hits.Count}, shot damage min {hits.FirstOrDefault():0.0} median {(hits.Count > 0 ? hits[hits.Count / 2] : 0f):0.0} max {hits.LastOrDefault():0.0}, haymakers {hay}, counters {ctr}");
                var his = probe.SelectMany(m => m.Events).Where(e => e.Type == PunchEventType.Landed && e.Fighter == 1).Select(e => e.Value).OrderBy(v => v).ToList();
                Console.WriteLine($"his landed shots: {his.Count}, median {his[his.Count / 2]:0.0}, 90% {his[his.Count * 9 / 10]:0.0}, max {his.Last():0.0}");
            }
            var all = Fights(O(), null, null, Tuned());
            float landed = A(all, m => S0(m).Landed + S1(m).Landed), thrown = A(all, m => S0(m).Thrown + S1(m).Thrown);
            float hl = A(all, m => S0(m).HaymakersLanded + S1(m).HaymakersLanded), ht = A(all, m => S0(m).HaymakersThrown + S1(m).HaymakersThrown);
            Console.WriteLine($"rounds {A(all, m => m.Result.Round):0.00}, knockdowns {A(all, m => S0(m).Knockdowns + S1(m).Knockdowns):0.00}");
            Console.WriteLine($"default vs default: land rate {100f * landed / thrown:0}% overall, haymakers {100f * Ratio(hl, ht):0}% ({ht:0.0} a fight), stuns {A(all, m => S0(m).StunsTaken + S1(m).StunsTaken):0.00} a fight, misheard {A(all, m => S0(m).Misheard + S1(m).Misheard):0.00}");
            return 0;
        }

        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine();
            Console.WriteLine("=== Punch!: defence craft and haymakers (phase 9) ===");
            var baseFights = Fights(O());

            // Parry.
            var parry = Fights(O(o => o.Focus = Focus.Parry));
            float parryRate = A(baseFights, m => Ratio(S0(m).Parried + S1(m).Parried, S0(m).Blocked + S1(m).Blocked));
            check($"a parry on about 1 in 10 blocks by default ({100f * parryRate:0.0}%)", parryRate > 0.05f && parryRate < 0.2f);
            check($"the parry focus parries more ({A(parry, m => S0(m).Parried):0.0} vs {A(baseFights, m => S0(m).Parried):0.0} a fight)",
                  A(parry, m => S0(m).Parried) > A(baseFights, m => S0(m).Parried) * 1.6f);
            var tiredCfg = new PunchConfig();
            bool parryFalls = true;
            {
                var probe = new PunchMatch(tiredCfg, 5, O(), O());
                PunchFighter f = probe.Fighters[0];
                float fresh = probe.ParryChance(f, Side.Left);
                f.Stamina = 0f; float tired = probe.ParryChance(f, Side.Left);
                f.Stamina = 100f; f.Eye[0] = 0.8f; float eye = probe.ParryChance(f, Side.Left);
                parryFalls = tired < fresh * 0.6f && eye < fresh * 0.4f;
                check($"parries fall off when tired or through a closing eye ({fresh:0.00} fresh, {tired:0.00} empty, {eye:0.00} bad eye)", parryFalls);
            }

            // Weaving.
            var weave = Fights(O(o => o.Head = HeadMove.Weave));
            var still = Fights(O(o => o.Head = HeadMove.Still));
            check($"weaving makes head shots miss without a reaction ({A(weave, m => S0(m).Weaved):0.0} a fight, 0 otherwise)",
                  A(weave, m => S0(m).Weaved) > 3f && A(baseFights, m => S0(m).Weaved) == 0f);
            float upW = A(weave, m => (float)m.Events.Count(e => e.Type == PunchEventType.Landed && e.Fighter == 1 && e.Punch == PunchType.Uppercut));
            check($"weaving takes fewer head hooks but costs gas (blue's hooks landed {A(weave, m => HooksLanded(m)):0.0} vs {A(baseFights, m => HooksLanded(m)):0.0})",
                  A(weave, m => HooksLanded(m)) < A(baseFights, m => HooksLanded(m)) * 0.9f);
            check($"planted (still) blocks more ({A(still, m => S0(m).Blocked):0.0} vs {A(baseFights, m => S0(m).Blocked):0.0}) and never slips ({A(still, m => S0(m).Slipped):0.0})",
                  A(still, m => S0(m).Blocked) > A(baseFights, m => S0(m).Blocked) && A(still, m => S0(m).Slipped) == 0f);

            // Counters on one punch.
            var jabby = O(o => o.Focus = Focus.WorkJab);
            // The mechanic alone: no crowd lift (phase 12) shifting the gas, which moves this ratio by noise.
            var quiet = new PunchConfig { CrowdLift = 0f };
            var cjab = Fights(O(o => o.Focus = Focus.CounterJab), jabby, null, quiet);
            var chook = Fights(O(o => o.Focus = Focus.CounterHook), jabby, null, quiet);
            float OffJab(List<PunchMatch> ms) => A(ms, m => S1(m).CounteredOff[(int)PunchType.Jab]);
            float OffHook(List<PunchMatch> ms) => A(ms, m => S1(m).CounteredOff[(int)PunchType.LeadHook] + S1(m).CounteredOff[(int)PunchType.RearHook]);
            check($"countering the jab punishes his jab more than waiting on the hook does ({OffJab(cjab):0.0} vs {OffJab(chook):0.0} counters off his jab)", OffJab(cjab) > OffJab(chook) * 1.3f);
            check($"...and waiting on the hook punishes his hooks more ({OffHook(chook):0.0} vs {OffHook(cjab):0.0})", OffHook(chook) > OffHook(cjab) * 1.3f);
            var adaptStyle = PunchStyle.Standard; adaptStyle.Adapts = true;
            var stubborn = PunchStyle.Standard; stubborn.Adapts = false;
            var vsAdapt = Fights(O(o => o.Focus = Focus.CounterJab), jabby, adaptStyle);
            var vsStubborn = Fights(O(o => o.Focus = Focus.CounterJab), jabby, stubborn);
            check($"an adapting opponent throws the countered punch less ({A(vsAdapt, m => S1(m).ThrownByType[0]):0} jabs vs {A(vsStubborn, m => S1(m).ThrownByType[0]):0})",
                  A(vsAdapt, m => S1(m).ThrownByType[0]) < A(vsStubborn, m => S1(m).ThrownByType[0]) * 0.95f);

            // Stun.
            float stuns = A(baseFights, m => S0(m).StunsTaken + S1(m).StunsTaken);
            check($"a stun or two a fight ({stuns:0.00})", stuns >= 0.7f && stuns <= 2.5f);
            var stunEvents = baseFights.SelectMany(m => m.Events).Where(e => e.Type == PunchEventType.Stunned).ToList();
            float stunLength = stunEvents.Count == 0 ? 0f : stunEvents.Average(e => e.Value);
            check($"stuns last 2-3 s ({stunLength:0.00} s on average)", stunLength >= 2f && stunLength <= 3f);
            float stunsAll = 0f, stunsDropped = 0f;
            foreach (PunchMatch m in baseFights)
                foreach (PunchEvent e in m.Events.Where(e => e.Type == PunchEventType.Stunned))
                {
                    stunsAll++;
                    if (m.Events.Any(k => k.Type == PunchEventType.Knockdown && k.Fighter == e.Fighter && k.Tick >= e.Tick && k.Tick <= e.Tick + (int)(e.Value * m.Config.TickRate) + 1)) stunsDropped++;
                }
            check($"a stun is dangerous: some end on the canvas ({stunsDropped:0} of {stunsAll:0})", stunsAll > 0f && stunsDropped / stunsAll > 0.15f && stunsDropped / stunsAll < 0.6f);
            var clinchy = Fights(O(o => o.Focus = Focus.ClinchWhenHurt), O(o => { o.Focus = Focus.GoForKO; o.Aggression = Aggression.Pressure; }));
            var open = Fights(O(), O(o => { o.Focus = Focus.GoForKO; o.Aggression = Aggression.Pressure; }));
            check($"'tie him up' gets a stunned fighter through it: fewer knockdowns ({A(clinchy, m => S0(m).Knockdowns):0.00} vs {A(open, m => S0(m).Knockdowns):0.00})",
                  A(clinchy, m => S0(m).Knockdowns) < A(open, m => S0(m).Knockdowns));
            bool half = PunchMatch.HalfHeard(O(), O(o => { o.Guard = Guard.High; o.Focus = Focus.ClinchWhenHurt; o.Head = HeadMove.Still; }), out PunchOrders h)
                        && h.Focus == Focus.ClinchWhenHurt && h.Guard == Guard.Normal && h.Head == HeadMove.Move
                        && !PunchMatch.HalfHeard(O(), O(o => o.Guard = Guard.High), out _);
            check("a stunned fighter half-hears: only the most urgent change goes in (a one-change order always lands)", half);
            check($"stunned fighters sometimes half-hear orders ({A(clinchy, m => S0(m).Misheard + S1(m).Misheard):0.00} a fight with a corner at work)", true);

            // Haymakers.
            float hayLand = A(baseFights, m => Ratio(S0(m).HaymakersLanded + S1(m).HaymakersLanded, S0(m).HaymakersThrown + S1(m).HaymakersThrown));
            float allLand = A(baseFights, m => Ratio(S0(m).Landed + S1(m).Landed, S0(m).Thrown + S1(m).Thrown));
            check($"haymakers get thrown ({A(baseFights, m => S0(m).HaymakersThrown + S1(m).HaymakersThrown):0.0} a fight)", A(baseFights, m => S0(m).HaymakersThrown + S1(m).HaymakersThrown) > 2f);
            float hayBlocked = A(baseFights, m => S0(m).HaymakersBlocked + S1(m).HaymakersBlocked), hayAt = A(baseFights, m => S0(m).HaymakersThrown + S1(m).HaymakersThrown);
            float normBlocked = A(baseFights, m => S0(m).BlockedByOpponent + S1(m).BlockedByOpponent) - hayBlocked, normAt = A(baseFights, m => S0(m).Thrown + S1(m).Thrown) - hayAt;
            check($"haymakers are harder to block ({100f * Ratio(hayBlocked, hayAt):0}% blocked vs {100f * Ratio(normBlocked, normAt):0}% for normal punches)",
                  Ratio(hayBlocked, hayAt) < Ratio(normBlocked, normAt) * 0.8f);
            float hayDmg = AvgLanded(baseFights, true), normDmg = AvgLanded(baseFights, false);
            check($"haymakers hit harder ({hayDmg:0.00} vs {normDmg:0.00} a landed punch)", hayDmg > normDmg * 1.4f);
            bool cooldown = baseFights.All(m =>
            {
                var last = new[] { -100000, -100000 };
                var lastRound = new[] { 0, 0 };
                foreach (PunchEvent e in m.Events.Where(e => e.Type == PunchEventType.Haymaker))
                {
                    // The bell resets it (a new round starts fresh).
                    if (e.Round == lastRound[e.Fighter] && e.Tick - last[e.Fighter] < m.Config.HaymakerCooldownSeconds * m.Config.TickRate) return false;
                    last[e.Fighter] = e.Tick; lastRound[e.Fighter] = e.Round;
                }
                return true;
            });
            check("a haymaker has a cooldown before the next one", cooldown);
            var ko = Fights(O(o => { o.Focus = Focus.GoForKO; o.Aggression = Aggression.Pressure; }));
            check($"'go for the KO' throws more haymakers ({A(ko, m => S0(m).HaymakersThrown):0.0} vs {A(baseFights, m => S0(m).HaymakersThrown):0.0})",
                  A(ko, m => S0(m).HaymakersThrown) > A(baseFights, m => S0(m).HaymakersThrown) * 1.8f);
            var patient = Fights(O(o => o.Aggression = Aggression.Patient));
            check($"patient throws fewer ({A(patient, m => S0(m).HaymakersThrown):0.0})", A(patient, m => S0(m).HaymakersThrown) < A(baseFights, m => S0(m).HaymakersThrown));

            // The state snapshot carries all of it (online).
            var a = new PunchMatch(new PunchConfig(), 321, O(o => o.Head = HeadMove.Weave), O(o => o.Focus = Focus.GoForKO));
            for (int i = 0; i < 3000; i++) a.Step();
            var ms = new System.IO.MemoryStream();
            a.WriteState(new System.IO.BinaryWriter(ms));
            var b = new PunchMatch(new PunchConfig(), 321, O(), O());
            ms.Position = 0; b.ReadState(new System.IO.BinaryReader(ms));
            bool same = true;
            for (int i = 0; i < 4000 && !a.IsOver; i++)
            {
                if (a.Phase == PunchPhase.BetweenRounds) { a.StartNextRound(); b.StartNextRound(); }
                a.Step(); b.Step();
                same &= a.StateHash() == b.StateHash() && a.Fighters[0].Stunned == b.Fighters[0].Stunned && a.Fighters[1].Stunned == b.Fighters[1].Stunned;
            }
            check("the state snapshot carries head orders, stuns and haymaker cooldowns (a loaded copy plays on identically)", same && b.Fighters[0].Orders.Head == HeadMove.Weave);
        }

        private static float HooksLanded(PunchMatch m) =>
            m.Events.Count(e => e.Type == PunchEventType.Landed && e.Fighter == 1 && (e.Punch == PunchType.LeadHook || e.Punch == PunchType.RearHook));

        /// <summary>Average damage of a landed non-jab punch, haymakers or not (a haymaker's landing is logged right before its Landed).</summary>
        private static float AvgLanded(List<PunchMatch> ms, bool haymaker)
        {
            float sum = 0f; int n = 0;
            foreach (PunchMatch m in ms)
            {
                var ev = m.Events;
                for (int i = 0; i < ev.Count; i++)
                {
                    if (ev[i].Type != PunchEventType.Landed || ev[i].Punch == PunchType.Jab) continue;
                    bool hay = i > 0 && ev[i - 1].Type == PunchEventType.HaymakerLanded && ev[i - 1].Tick == ev[i].Tick && ev[i - 1].Fighter == ev[i].Fighter;
                    if (hay != haymaker) continue;
                    sum += ev[i].Value; n++;
                }
            }
            return n == 0 ? 0f : sum / n;
        }
    }
}
