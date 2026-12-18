using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch!'s fight sim (phase 1): determinism, every standing order measurably changing what the fighter does, and the
    /// physical limits (stamina, eyes, cheeks, ribs, knockdowns). Compares are averaged over many seeded fights against
    /// the same plain opponent, so they test the tendency, not one lucky fight.
    /// </summary>
    internal static class PunchChecks
    {
        private const int Seeds = 40;

        private static PunchOrders O(Action<PunchOrders> set = null) { var o = new PunchOrders(); set?.Invoke(o); return o; }

        /// <summary>Runs fighter 0 with <paramref name="mine"/> against fighter 1 with <paramref name="theirs"/> over every seed.</summary>
        private static List<PunchMatch> Fights(PunchOrders mine, PunchOrders theirs = null, Action<PunchMatch> everyTick = null, PunchConfig cfg = null, bool title = false)
        {
            var list = new List<PunchMatch>();
            for (int s = 1; s <= Seeds; s++)
            {
                var m = new PunchMatch(cfg ?? new PunchConfig(), s * 7919, mine, theirs ?? O(), title);
                m.RunToEnd(null, everyTick);
                list.Add(m);
            }
            return list;
        }

        private static float Avg(List<PunchMatch> ms, Func<PunchMatch, float> f) => ms.Average(f);
        private static float PerMinute(PunchMatch m, float x) => x / MathF.Max(1f, m.Tick / (60f * m.Config.TickRate));

        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine();
            Console.WriteLine("=== Punch!: fight sim ===");
            Determinism(check);
            Rounds(check);
            OrderTiming(check);
            OrdersChangeBehaviour(check);
            PhysicalLimits(check);
            Balance(check);
        }

        // ------------------------------------------------------------

        private static void Determinism(Action<string, bool> check)
        {
            ulong Hash(int seed)
            {
                var m = new PunchMatch(new PunchConfig(), seed, O(o => o.Aggression = Aggression.Pressure), O(o => o.Guard = Guard.High));
                // Orders mid-fight too, at fixed ticks.
                m.RunToEnd(x => x.GiveOrders(0, O(o => o.Target = Target.Body), out _),
                           x => { if (x.Tick == 2000) x.GiveOrders(1, O(o => o.Tempo = Tempo.Busy), out _); });
                return m.StateHash() ^ (ulong)m.Events.Count;
            }
            check("punch: same seed and orders give the same fight", Hash(11) == Hash(11) && Hash(12) == Hash(12));
            check("punch: different seeds give different fights", Hash(11) != Hash(12));
        }

        private static void Rounds(Action<string, bool> check)
        {
            var normal = Fights(O());
            var title = Fights(O(), null, null, null, true);
            check("punch: fights last at most 3 rounds", normal.All(m => m.IsOver && m.Round <= 3));
            // Heavy hands (2026-12-17): two fighters nobody coaches now always finish early, so "both ways" and "goes long"
            // are checked on fights with a corner on each side, as every fight in the game has.
            List<PunchMatch> Cornered(bool t) => Enumerable.Range(1, Seeds).Select(s => PunchOdds.Play(
                new FightSpec { Seed = s * 7919, Title = t, Styles = new[] { PunchStyle.Standard, PunchStyle.Standard } }, null, 0)).ToList();
            var cornered = Cornered(false);
            var corneredTitle = Cornered(true);
            check($"punch: title fights last at most 5 rounds (with corners {corneredTitle.Count(m => m.Round > 3)} of {corneredTitle.Count} go past the third)",
                title.All(m => m.IsOver && m.Round <= 5) && corneredTitle.All(m => m.IsOver && m.Round <= 5) && corneredTitle.Any(m => m.Round > 3));
            int ko = normal.Count(m => m.Result.Ending == FightEnding.KnockOut || m.Result.Ending == FightEnding.TechnicalKnockOut);
            int dec = normal.Count(m => m.Result.Ending == FightEnding.Decision || m.Result.Ending == FightEnding.Draw);
            int cko = cornered.Count(m => m.Result.Ending == FightEnding.KnockOut || m.Result.Ending == FightEnding.TechnicalKnockOut);
            int cdec = cornered.Count(m => m.Result.Ending == FightEnding.Decision || m.Result.Ending == FightEnding.Draw);
            float landRate = Avg(normal, m => (m.Fighters[0].Stats.Landed + m.Fighters[1].Stats.Landed) / MathF.Max(1f, m.Fighters[0].Stats.Thrown + m.Fighters[1].Stats.Thrown));
            Console.WriteLine($"   even fights: {landRate:P0} of punches land; {ko} stoppages, {dec} decisions of {normal.Count}; avg {Avg(normal, m => m.Fighters[0].Stats.Thrown + m.Fighters[1].Stats.Thrown) / Avg(normal, m => m.Tick / 3600f):0} punches a minute, " +
                              $"{Avg(normal, m => m.Fighters[0].Stats.Knockdowns + m.Fighters[1].Stats.Knockdowns):0.00} knockdowns a fight");
            float firstKd = Avg(normal.Where(m => m.Events.Any(e => e.Type == PunchEventType.Knockdown)).ToList(), m => m.Events.First(e => e.Type == PunchEventType.Knockdown).Tick / (float)m.Config.TickRate);
            Console.WriteLine($"   first knockdown at {firstKd:0} s on average; body-shot knockdowns {normal.Sum(m => m.Fighters[0].Stats.BodyKnockdowns + m.Fighters[1].Stats.BodyKnockdowns)}; " +
                              $"health lost to blocks {Avg(normal, m => m.Events.Where(e => e.Type == PunchEventType.Blocked).Sum(e => e.Value)):0}, to landed head shots {Avg(normal, m => m.Fighters[0].Stats.HeadTaken + m.Fighters[1].Stats.HeadTaken):0} a fight; " +
                              $"stamina avg at knockdown {Avg(normal, m => m.Fighters[0].Stamina):0}");
            check($"punch: even fights with corners end both ways ({cko} stoppages, {cdec} decisions)", cko > 0 && cdec > 0);
        }

        private static void OrderTiming(Action<string, bool> check)
        {
            var cfg = new PunchConfig();
            var m = new PunchMatch(cfg, 5, O(), O());
            for (int i = 0; i < 300; i++) m.Step();
            bool first = m.GiveOrders(0, O(o => o.Guard = Guard.High), out _);
            int heardAt = m.Tick;
            bool tooSoon = m.GiveOrders(0, O(o => o.Guard = Guard.Low), out string why);
            int ack = (int)(cfg.OrderAckSeconds * cfg.TickRate);
            for (int i = 0; i < ack - 1; i++) m.Step();
            bool notYet = m.Fighters[0].Orders.Guard == Guard.Normal;
            m.Step();
            bool applied = m.Fighters[0].Orders.Guard == Guard.High;
            while (m.Tick < heardAt + (int)(cfg.OrderCooldownSeconds * cfg.TickRate)) m.Step();
            bool afterCooldown = m.GiveOrders(0, O(o => o.Guard = Guard.Low), out _);
            check($"punch: orders heard, applied after {cfg.OrderAckSeconds} s, next refused for {cfg.OrderCooldownSeconds} s ({why})", first && !tooSoon && notYet && applied && afterCooldown);
        }

        // ------------------------------------------------------------

        private static void OrdersChangeBehaviour(Action<string, bool> check)
        {
            float Rate(List<PunchMatch> ms) => Avg(ms, m => PerMinute(m, m.Fighters[0].Stats.Thrown));

            var slow = Fights(O(o => o.Tempo = Tempo.Slow));
            var busy = Fights(O(o => o.Tempo = Tempo.Busy));
            check($"punch order: tempo busy throws more than slow ({Rate(busy):0.0} vs {Rate(slow):0.0} a minute)", Rate(busy) > Rate(slow) * 1.3f);

            var survive = Fights(O(o => o.Aggression = Aggression.Survive));
            var allOut = Fights(O(o => o.Aggression = Aggression.AllOut));
            check($"punch order: all-out throws more than survive ({Rate(allOut):0.0} vs {Rate(survive):0.0} a minute)", Rate(allOut) > Rate(survive) * 2f);
            foreach (var (label, ms) in new[] { ("survive", survive), ("all-out", allOut) })
            {
                FighterStats d = null; int[] ch = new int[5]; int late = 0, inTime = 0, sb = 0, sl = 0, du = 0, bl = 0, opThrown = 0, opLanded = 0, busyHit = 0;
                foreach (var m in ms)
                {
                    d = m.Fighters[0].Stats; for (int i = 0; i < 5; i++) ch[i] += d.DefensesChosen[i];
                    late += d.ReactionsLate; inTime += d.ReactionsInTime; sb += d.SteppedBack; sl += d.Slipped; du += d.Ducked; bl += d.Blocked;
                    opThrown += m.Fighters[1].Stats.Thrown; opLanded += m.Fighters[1].Stats.Landed; busyHit += m.Fighters[1].Stats.Countered;
                }
                Console.WriteLine($"   [{label}] their punches {opThrown}, landed {opLanded} (on a busy fighter {busyHit}); reactions in time {inTime}, late {late}; chose block {ch[1]} slip {ch[2]} duck {ch[3]} step {ch[4]}; stopped: blocked {bl} slipped {sl} ducked {du} stepped {sb}");
            }
            // Defence: the share of the opponent's punches that land.
            float LandedOn(List<PunchMatch> ms) => Avg(ms, m => m.Fighters[1].Stats.Landed / MathF.Max(1f, m.Fighters[1].Stats.Thrown));
            check($"punch order: survive gets hit by fewer punches than all-out ({LandedOn(survive):P0} vs {LandedOn(allOut):P0} of theirs land)", LandedOn(survive) < LandedOn(allOut) - 0.05f);

            var high = Fights(O(o => o.Guard = Guard.High), O(o => o.Target = Target.Mixed));
            var low = Fights(O(o => o.Guard = Guard.Low), O(o => o.Target = Target.Mixed));
            float HeadIn(List<PunchMatch> ms) => Avg(ms, m => PerMinute(m, m.Fighters[0].Stats.HeadTaken));
            float BodyIn(List<PunchMatch> ms) => Avg(ms, m => PerMinute(m, m.Fighters[0].Stats.BodyTaken));
            check($"punch order: high guard takes less to the head than low ({HeadIn(high):0.0} vs {HeadIn(low):0.0})", HeadIn(high) < HeadIn(low) * 0.85f);
            check($"punch order: low guard takes less to the body than high ({BodyIn(low):0.0} vs {BodyIn(high):0.0})", BodyIn(low) < BodyIn(high) * 0.85f);

            var head = Fights(O(o => o.Target = Target.Head));
            var body = Fights(O(o => o.Target = Target.Body));
            float BodyShare(List<PunchMatch> ms) => Avg(ms, m => m.Fighters[0].Stats.DamageDealtBody / MathF.Max(1f, m.Fighters[0].Stats.DamageDealtBody + m.Fighters[0].Stats.DamageDealtHead));
            check($"punch order: target body puts damage downstairs ({BodyShare(body):P0} vs {BodyShare(head):P0} for target head)", BodyShare(body) > 0.6f && BodyShare(head) < 0.15f);

            var left = Fights(O(o => o.Target = Target.LeftSide));
            var right = Fights(O(o => o.Target = Target.RightSide));
            float LeftShare(List<PunchMatch> ms) => Avg(ms, m =>
            {
                FighterStats t = m.Fighters[1].Stats;
                float l = t.CheekTaken[0] + t.RibsTaken[0], r = t.CheekTaken[1] + t.RibsTaken[1];
                return l / MathF.Max(1f, l + r);
            });
            check($"punch order: target a side hits that side ({LeftShare(left):P0} left when told left, {1f - LeftShare(right):P0} right when told right)", LeftShare(left) > 0.7f && LeftShare(right) < 0.3f);

            var inside = Fights(O(o => o.Range = RangePref.Inside));
            var outside = Fights(O(o => o.Range = RangePref.Outside), O(o => o.Range = RangePref.Outside));
            float Dist(List<PunchMatch> ms) => Avg(ms, m => m.Fighters[0].Stats.AverageDistance);
            check($"punch order: range inside fights closer than outside ({Dist(inside):0} vs {Dist(outside):0})", Dist(inside) < Dist(outside) - 30f);

            var jab = Fights(O(o => o.Focus = Focus.WorkJab));
            float JabShare(List<PunchMatch> ms) => Avg(ms, m => m.Fighters[0].Stats.ThrownByType[(int)PunchType.Jab] / MathF.Max(1f, m.Fighters[0].Stats.Thrown));
            check($"punch order: work the jab throws more jabs ({JabShare(jab):P0} vs {JabShare(slow):P0})", JabShare(jab) > JabShare(slow) + 0.2f);

            var counter = Fights(O(o => o.Focus = Focus.CounterRight), O(o => o.Aggression = Aggression.Pressure));
            var plain = Fights(O(), O(o => o.Aggression = Aggression.Pressure));
            float CounterShare(List<PunchMatch> ms) => Avg(ms, m =>
            {
                int[] d = m.Fighters[0].Stats.DefensesChosen;
                return (d[(int)Defense.Slip] + d[(int)Defense.Duck]) / MathF.Max(1f, d[1] + d[2] + d[3] + d[4]);
            });
            float Counters(List<PunchMatch> ms) => Avg(ms, m => PerMinute(m, m.Fighters[0].Stats.CounterShotsLanded));
            check($"punch order: counter the right lands more counter shots ({Counters(counter):0.0} vs {Counters(plain):0.0} a minute)", Counters(counter) > Counters(plain) * 1.3f);
            check($"punch order: counter the right slips more ({CounterShare(counter):P0} of defences vs {CounterShare(plain):P0})", CounterShare(counter) > CounterShare(plain) + 0.15f);

            var protL = Fights(O(o => o.Focus = Focus.ProtectLeft));
            float StopL(List<PunchMatch> ms) => Avg(ms, m => m.Fighters[0].Stats.HeadPunchesStopped[0] / MathF.Max(1f, m.Fighters[0].Stats.HeadPunchesAt[0]));
            float StopR(List<PunchMatch> ms) => Avg(ms, m => m.Fighters[0].Stats.HeadPunchesStopped[1] / MathF.Max(1f, m.Fighters[0].Stats.HeadPunchesAt[1]));
            check($"punch order: protect the left side stops more on the left ({StopL(protL):P0} left vs {StopR(protL):P0} right)", StopL(protL) > StopR(protL) + 0.1f);

            var offRopes = Fights(O(o => o.Focus = Focus.StayOffRopes), O(o => o.Aggression = Aggression.AllOut));
            var anyRopes = Fights(O(o => o.Aggression = Aggression.Patient), O(o => o.Aggression = Aggression.AllOut));
            float Ropes(List<PunchMatch> ms) => Avg(ms, m => m.Fighters[0].Stats.TicksOnRopes / (float)Math.Max(1L, m.Fighters[0].Stats.DistanceSamples));
            check($"punch order: stay off the ropes spends less time on them ({Ropes(offRopes):P1} vs {Ropes(anyRopes):P1})", Ropes(offRopes) < Ropes(anyRopes));

            var clinch = Fights(O(o => o.Focus = Focus.ClinchWhenHurt), O(o => o.Aggression = Aggression.AllOut));
            int clinches = clinch.Sum(m => m.Events.Count(e => e.Type == PunchEventType.Clinch && e.Fighter == 0));
            int clinchesPlain = Fights(O(), O(o => o.Aggression = Aggression.AllOut)).Sum(m => m.Events.Count(e => e.Type == PunchEventType.Clinch && e.Fighter == 0));
            check($"punch order: clinch when hurt clinches ({clinches} vs {clinchesPlain} without the order)", clinches > 0 && clinchesPlain == 0);

            // Stay down till eight: every get-up comes at 8 or later (if the body could get up sooner).
            var stayDown = Fights(O(o => o.GetUpAtCount = 8), O(o => o.Aggression = Aggression.AllOut));
            var ups = stayDown.SelectMany(m => m.Events.Where(e => e.Type == PunchEventType.GetUp && e.Fighter == 0)).ToList();
            var upsPlain = Fights(O(), O(o => o.Aggression = Aggression.AllOut)).SelectMany(m => m.Events.Where(e => e.Type == PunchEventType.GetUp && e.Fighter == 0)).ToList();
            check($"punch order: stay down till eight ({ups.Count} get-ups, earliest at {(ups.Count > 0 ? ups.Min(e => e.Value) : 0)}; without it earliest {(upsPlain.Count > 0 ? upsPlain.Min(e => e.Value) : 0)})",
                  ups.Count > 0 && ups.All(e => e.Value >= 8) && upsPlain.Any(e => e.Value < 8));
        }

        // ------------------------------------------------------------

        private static void PhysicalLimits(Action<string, bool> check)
        {
            // Tiredness slows punches and empties them.
            var fresh = Fights(O(), null, m => m.Fighters[0].Stamina = 100f);
            var gassed = Fights(O(o => o.Aggression = Aggression.AllOut), null, m => m.Fighters[0].Stamina = 1f);
            var freshAllOut = Fights(O(o => o.Aggression = Aggression.AllOut), null, m => m.Fighters[0].Stamina = 100f);
            float WindUp(List<PunchMatch> ms) => Avg(ms, m => m.Fighters[0].Stats.AverageWindUp);
            float PerLanded(List<PunchMatch> ms) => Avg(ms, m => (m.Fighters[0].Stats.DamageDealtHead + m.Fighters[0].Stats.DamageDealtBody) / MathF.Max(1f, m.Fighters[0].Stats.Landed));
            check($"punch limit: a gassed fighter's punches wind up slower ({WindUp(gassed):0.0} vs {WindUp(freshAllOut):0.0} ticks)", WindUp(gassed) > WindUp(freshAllOut) * 1.5f);
            check($"punch limit: a gassed fighter's punches hit softer ({PerLanded(gassed):0.0} vs {PerLanded(freshAllOut):0.0} a landed punch)", PerLanded(gassed) < PerLanded(freshAllOut) * 0.75f);
            check($"punch limit: told all-out, a gassed fighter still throws ({Avg(gassed, m => PerMinute(m, m.Fighters[0].Stats.Thrown)):0.0} a minute)", Avg(gassed, m => m.Fighters[0].Stats.Thrown) > 10);
            _ = fresh;

            // Regen factor: cheeks slow it, ribs heavily.
            var cfg = new PunchConfig();
            var probe = new PunchMatch(cfg, 1, O(), O());
            PunchFighter pf = probe.Fighters[0];
            float clean = probe.RegenFactor(pf);
            pf.Cheek[0] = 1f; float oneCheek = probe.RegenFactor(pf);
            pf.Cheek[1] = 1f; float cheeks = probe.RegenFactor(pf);
            pf.Cheek[0] = pf.Cheek[1] = 0f; pf.Ribs[0] = 1f; float oneRib = probe.RegenFactor(pf);
            pf.Ribs[1] = 1f; float ribs = probe.RegenFactor(pf);
            check($"punch limit: stamina recovery clean {clean:P0}; one cheek {oneCheek:P0}, both {cheeks:P0}; one side's ribs {oneRib:P0}, both {ribs:P0}",
                  clean == 1f && oneCheek < clean && cheeks < oneCheek && oneRib < oneCheek && ribs < cheeks && ribs <= 0.25f);

            // Busted ribs, in a fight: the hurt fighter gets less stamina back.
            var ribbed = Fights(O(), null, m => { m.Fighters[0].Ribs[0] = m.Fighters[0].Ribs[1] = 0.8f; });
            var unhurt = Fights(O());
            float Regained(List<PunchMatch> ms) => Avg(ms, m => PerMinute(m, m.Fighters[0].Stats.StaminaRegained));
            check($"punch limit: busted ribs get much less stamina back ({Regained(ribbed):0} vs {Regained(unhurt):0} a minute)", Regained(ribbed) < Regained(unhurt) * 0.6f);

            // Body work hurts stamina, head work hurts health.
            var stamSum = new double[2]; var stamN = new long[2];
            var bodyWork = Fights(O(o => o.Target = Target.Body), null, m => { stamSum[0] += m.Fighters[1].Stamina; stamN[0]++; });
            var headWork = Fights(O(o => o.Target = Target.Head), null, m => { stamSum[1] += m.Fighters[1].Stamina; stamN[1]++; });
            float bodyStam = (float)(stamSum[0] / stamN[0]), headStam = (float)(stamSum[1] / stamN[1]);
            check($"punch limit: body work drains the opponent's stamina (theirs averages {bodyStam:0} vs {headStam:0} against head work)", bodyStam < headStam - 5f);
            float HealthLost(List<PunchMatch> ms) => Avg(ms, m => PerMinute(m, m.Fighters[1].Stats.HeadTaken + m.Fighters[1].Stats.BodyTaken * m.Config.BodyHealthFraction));
            check($"punch limit: head work takes more health ({HealthLost(headWork):0.0} vs {HealthLost(bodyWork):0.0} a minute)", HealthLost(headWork) > HealthLost(bodyWork) * 1.4f);
            int bodyKds = bodyWork.Sum(m => m.Fighters[1].Stats.BodyKnockdowns) + Fights(O(o => { o.Target = Target.Body; o.Aggression = Aggression.Pressure; })).Sum(m => m.Fighters[1].Stats.BodyKnockdowns);
            int headBodyKds = headWork.Sum(m => m.Fighters[1].Stats.BodyKnockdowns);
            check($"punch limit: sustained body work can drop them (body-shot knockdowns: {bodyKds} from body work, {headBodyKds} from head work)", bodyKds > 0);

            // A hurt cheek takes extra damage.
            var cheekHurt = Fights(O(o => o.Target = Target.Head), null, m => { m.Fighters[1].Cheek[0] = 1f; m.Fighters[1].Cheek[1] = 0f; });
            var hits = cheekHurt.SelectMany(m => m.Events.Where(e => e.Type == PunchEventType.Landed && e.Fighter == 0 && m.Config.Punch(e.Punch).Zone == Zone.Head && !IsCounterLanding(m, e))).ToList();
            float avgL = Mean(hits.Where(e => e.Side == Side.Left && e.Punch == PunchType.Cross).Select(e => e.Value));
            float avgR = Mean(hits.Where(e => e.Side == Side.Right && e.Punch == PunchType.Cross).Select(e => e.Value));
            check($"punch limit: a busted cheek takes more (crosses do {avgL:0.0} to the hurt left cheek, {avgR:0.0} to the right)", avgL > avgR * 1.3f);

            // A damaged eye: punches from that side get seen late.
            var eyeHurt = Fights(O(), O(o => o.Target = Target.Head), m => { m.Fighters[0].Eye[0] = 1f; m.Fighters[0].Eye[1] = 0f; });
            float eyeEnd = Avg(Fights(O()), m => (m.Fighters[0].Eye[0] + m.Fighters[0].Eye[1] + m.Fighters[1].Eye[0] + m.Fighters[1].Eye[1]) / 4f);
            Console.WriteLine($"   eyes at the final bell average {eyeEnd:P0} shut");
            float sL = Avg(eyeHurt, m => m.Fighters[0].Stats.HeadPunchesStopped[0] / MathF.Max(1f, m.Fighters[0].Stats.HeadPunchesAt[0]));
            float sR = Avg(eyeHurt, m => m.Fighters[0].Stats.HeadPunchesStopped[1] / MathF.Max(1f, m.Fighters[0].Stats.HeadPunchesAt[1]));
            check($"punch limit: a closed left eye stops fewer punches on the left ({sL:P0} vs {sR:P0})", sL < sR - 0.08f);

            // Can't step back with the ropes behind you: pinned on the ropes vs pinned in open ring, told to survive.
            int StepBacksChosen(float x)
            {
                int n = 0;
                for (int seed = 1; seed <= 10; seed++)
                {
                    var mm = new PunchMatch(new PunchConfig(), seed, O(o => o.Aggression = Aggression.Survive), O(o => o.Aggression = Aggression.Pressure));
                    for (int t = 0; t < 1800 && mm.Phase == PunchPhase.Fighting; t++)
                    {
                        mm.Fighters[0].Position = new CVec(x, mm.Config.RingSize * 0.5f);
                        mm.Step();
                    }
                    n += mm.Fighters[0].Stats.DefensesChosen[(int)Defense.StepBack];
                }
                return n;
            }
            int onRopes = StepBacksChosen(25f), open = StepBacksChosen(260f);
            check($"punch limit: no step-backs with the ropes behind ({onRopes} on the ropes, {open} in open ring)", onRopes == 0 && open > 0);
        }

        private static bool IsCounterLanding(PunchMatch m, PunchEvent landed) =>
            m.Events.Any(e => e.Type == PunchEventType.Countered && e.Tick == landed.Tick && e.Fighter == landed.Fighter);

        private static float Mean(IEnumerable<float> xs) { var l = xs.ToList(); return l.Count == 0 ? 0f : l.Average(); }

        // ------------------------------------------------------------

        private static void Balance(Action<string, bool> check)
        {
            var same = new List<PunchMatch>();
            for (int seed = 1; seed <= 200; seed++) { var m = new PunchMatch(new PunchConfig(), seed * 104729, O(), O()); m.RunToEnd(); same.Add(m); }
            int w0 = same.Count(m => m.Result.Winner == 0), w1 = same.Count(m => m.Result.Winner == 1);
            check($"punch balance: identical orders split the wins ({w0}-{w1}, {same.Count - w0 - w1} draws)", Math.Abs(w0 - w1) <= 40);

            // Some plan should beat doing nothing in particular, and none should win everything.
            var plans = new (string name, PunchOrders o)[]
            {
                ("pressure", O(o => o.Aggression = Aggression.Pressure)),
                ("all-out busy", O(o => { o.Aggression = Aggression.AllOut; o.Tempo = Tempo.Busy; })),
                ("patient counter", O(o => { o.Aggression = Aggression.Patient; o.Focus = Focus.CounterRight; })),
                ("body work", O(o => o.Target = Target.Body)),
                ("high guard jab", O(o => { o.Guard = Guard.High; o.Focus = Focus.WorkJab; o.Range = RangePref.Outside; })),
                ("survive", O(o => o.Aggression = Aggression.Survive)),
            };
            var line = new List<string>();
            int max = 0;
            foreach (var (name, o) in plans)
            {
                var fs = Fights(o);
                int w = fs.Count(m => m.Result.Winner == 0);
                max = Math.Max(max, w);
                line.Add($"{name} {w}/{fs.Count}");
            }
            Console.WriteLine("   vs plain steady: " + string.Join(", ", line));

            // Every strong plan should have an answer the other corner can call.
            PunchOrders bodyWork = plans[3].o, jabOut = plans[4].o;
            var answers = new (string plan, PunchOrders o, string answer, PunchOrders a)[]
            {
                ("body work", bodyWork, "low guard", O(o => o.Guard = Guard.Low)),
                ("body work", bodyWork, "low guard + body work back", O(o => { o.Guard = Guard.Low; o.Target = Target.Body; })),
                ("high guard jab", jabOut, "pressure inside", O(o => { o.Aggression = Aggression.Pressure; o.Range = RangePref.Inside; })),
                ("high guard jab", jabOut, "body work inside", O(o => { o.Target = Target.Body; o.Range = RangePref.Inside; })),
                ("high guard jab", jabOut, "high guard jab", jabOut),
            };
            var answered = new Dictionary<string, bool>();
            foreach (var (plan, o, answer, a) in answers)
            {
                var fs = Fights(o, a);
                int pw = fs.Count(m => m.Result.Winner == 0), aw = fs.Count(m => m.Result.Winner == 1);
                Console.WriteLine($"   {plan} vs {answer}: {pw}-{aw}");
                answered[plan] = (answered.TryGetValue(plan, out bool was) && was) || (answer != plan && aw >= pw);
            }
            check("punch balance: the strongest plans each have an answer (body work, high guard jab)", answered.Values.All(v => v));
            check("punch balance: no single plan beats plain steady every time", max < Seeds);
        }
    }
}
