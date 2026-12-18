using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch! phase 10: dirty moves and a ref who responds. A clean fight stays clean; a dirty one pays when the ref sees
    /// it, and a sneaky one waits for his blind side. Complaints that are right sharpen him; whining gets the corner
    /// warned. The ref's way (strict, fair, lets them fight) changes what he sees and when he stops it.
    /// </summary>
    internal static class PunchFoulChecks
    {
        private const int Seeds = 60;

        private static PunchOrders O(Action<PunchOrders> set = null) { var o = new PunchOrders(); set?.Invoke(o); return o; }

        private static string[] _overrides = Array.Empty<string>();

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

        private sealed class Fight
        {
            public PunchMatch M;
            public double View; public int ViewSamples;
            public float SideView => ViewSamples > 0 ? (float)(View / ViewSamples) : 0f;
        }

        private static List<Fight> Fights(PunchOrders mine, PunchOrders theirs = null, RefKind referee = RefKind.Fair, PunchStyle style1 = null,
            Action<PunchMatch> everyTick = null, PunchConfig cfg = null, int seeds = Seeds)
        {
            var list = new List<Fight>();
            for (int s = 1; s <= seeds; s++)
            {
                var m = new PunchMatch(cfg ?? Tuned(), s * 7919, mine, theirs ?? O(), false, "Red", "Blue", null, style1, referee);
                var fight = new Fight { M = m };
                m.RunToEnd(null, x =>
                {
                    everyTick?.Invoke(x);
                    if (x.Tick % 10 == 0 && x.Fighters[0].State != FighterState.Clinch) { fight.View += x.RefView(0, FoulKind.LowBlow) / x.RefView(0, FoulKind.Late); fight.ViewSamples++; }
                });
                list.Add(fight);
            }
            return list;
        }

        private static float A(List<Fight> fs, Func<Fight, float> f) => fs.Average(f);
        private static FighterStats S0(Fight f) => f.M.Fighters[0].Stats;
        private static FighterStats S1(Fight f) => f.M.Fighters[1].Stats;
        private static float Ends(List<Fight> fs, FightEnding e) => fs.Count(f => f.M.Result.Ending == e) / (float)fs.Count;
        private static float Events(Fight f, PunchEventType t, int who = -2) => f.M.Events.Count(e => e.Type == t && (who == -2 || e.Fighter == who));

        private static string Line(string name, List<Fight> fs) =>
            $"{name,-22} {A(fs, f => S0(f).TotalFouls),5:0.0} {100f * A(fs, f => S0(f).TotalSeen) / MathF.Max(0.01f, A(fs, f => S0(f).TotalFouls)),5:0}% "
            + $"{A(fs, f => S0(f).Warnings),5:0.0} {A(fs, f => S0(f).PointsDeducted),5:0.0} {100f * fs.Count(f => f.M.Result.Ending == FightEnding.Disqualification && f.M.Result.Winner == 1) / (float)fs.Count,4:0}% "
            + $"{100f * fs.Count(f => f.M.Result.Winner == 0) / (float)fs.Count,4:0}% {A(fs, f => S1(f).Cuts),5:0.00} {A(fs, f => Events(f, PunchEventType.RefTime)),5:0.0} "
            + $"{100f * Ends(fs, FightEnding.NoContest),4:0}% {100f * Ends(fs, FightEnding.TechnicalDecision),4:0}% {A(fs, f => Events(f, PunchEventType.RefStoppage)),5:0.00} {A(fs, f => f.SideView),5:0.00}";

        /// <summary>SimRunner punch-p10 [Field=value...]: fouls and the ref, per plan and per ref.</summary>
        public static int Stats(string[] args)
        {
            _overrides = args.Skip(1).ToArray();
            Console.WriteLine($"{"red's plan / ref",-22} fouls  seen  warn  pts   DQd  win%  cuts  time    NC    TD  stops  view");
            foreach (RefKind k in Enum.GetValues(typeof(RefKind)))
            {
                Console.WriteLine(Line($"clean / {k}", Fights(O(), null, k)));
                Console.WriteLine(Line($"sneaky / {k}", Fights(O(o => o.Dirty = DirtyLevel.Sneaky), null, k)));
                Console.WriteLine(Line($"dirty / {k}", Fights(O(o => o.Dirty = DirtyLevel.Dirty), null, k)));
            }
            Console.WriteLine(Line("dirty low / Fair", Fights(O(o => { o.Dirty = DirtyLevel.Dirty; o.Foul = FoulKind.LowBlow; }))));
            Console.WriteLine(Line("dirty head / Fair", Fights(O(o => { o.Dirty = DirtyLevel.Dirty; o.Foul = FoulKind.Headbutt; o.Range = RangePref.Inside; }))));
            Console.WriteLine(Line("survive clinch / Strict", Fights(O(o => { o.Aggression = Aggression.Survive; o.Focus = Focus.ClinchWhenHurt; }), O(o => o.Aggression = Aggression.Pressure), RefKind.Strict)));
            var kettle = PunchOpponents.ById("kettle");
            var vsKettle = Fights(O(), kettle.RoundPlans[0].Clone(), RefKind.Fair, kettle);
            Console.WriteLine($"vs Kettle: his fouls {A(vsKettle, f => S1(f).TotalFouls):0.0}, seen {A(vsKettle, f => S1(f).TotalSeen):0.0}, points off {A(vsKettle, f => S1(f).PointsDeducted):0.0}, DQs {vsKettle.Count(f => f.M.Result.Ending == FightEnding.Disqualification)}");
            var plain = Fights(O());
            Console.WriteLine($"clean vs clean: fouls a fight {A(plain, f => S0(f).TotalFouls + S1(f).TotalFouls):0.00} (desperation), head clashes {A(plain, f => Events(f, PunchEventType.HeadClash)):0.00}, ref stoppages {A(plain, f => Events(f, PunchEventType.RefStoppage)):0.00}");
            return 0;
        }

        public static void Run(Action<string, bool> check)
        {
            var clean = Fights(O());
            var sneaky = Fights(O(o => o.Dirty = DirtyLevel.Sneaky));
            var dirty = Fights(O(o => o.Dirty = DirtyLevel.Dirty));

            // Clean stays clean (only the odd desperate foul), and the ref keeps a side view most of the time.
            float cleanFouls = A(clean, f => S0(f).TotalFouls - S0(f).FoulsThrown[(int)FoulKind.Holding]);
            check($"a clean fight stays clean: only the odd desperate foul ({cleanFouls:0.00} a fight)", cleanFouls < 0.6f);
            check($"the ref works the side: his view between them averages {A(clean, f => f.SideView):0.00} (0-1)", A(clean, f => f.SideView) > 0.55f);
            bool inRing = clean.All(f => f.M.Ref.Position.X > 0f && f.M.Ref.Position.Y > 0f && f.M.Ref.Position.X < f.M.Config.RingSize && f.M.Ref.Position.Y < f.M.Config.RingSize);
            check("the ref stays inside the ropes", inRing);

            // Dirty fouls a lot and pays; sneaky fouls less but gets away with more.
            float dirtyF = A(dirty, f => S0(f).TotalFouls), sneakyF = A(sneaky, f => S0(f).TotalFouls);
            float dirtySeen = A(dirty, f => S0(f).TotalSeen) / MathF.Max(0.01f, dirtyF), sneakySeen = A(sneaky, f => S0(f).TotalSeen) / MathF.Max(0.01f, sneakyF);
            check($"told to fight dirty, it fouls ({dirtyF:0.0} a fight) more than sneaky ({sneakyF:0.0})", dirtyF > 3f && dirtyF > sneakyF * 1.3f && sneakyF > 0.4f); // heavy hands (2026-12-17): shorter fights, fewer chances with the ref blind (was > 1)
            check($"sneaky fouls are seen less ({100f * sneakySeen:0}% vs {100f * dirtySeen:0}%)", sneakySeen < dirtySeen - 0.15f);
            // A DQ takes three points off, and with heavy hands (2026-12-17) most fights are over first: the DQ itself is
            // checked on fights made to last (light hands), where the ref gets the time.
            PunchConfig lasting = Tuned(); lasting.DamageScale = 0.09f; lasting.RestHealth = 15f;
            var longDirty = Fights(O(o => o.Dirty = DirtyLevel.Dirty), cfg: lasting);
            check($"seen fouls cost: warnings ({A(dirty, f => S0(f).Warnings):0.0}) then points ({A(dirty, f => S0(f).PointsDeducted):0.0}), and in fights that last, some DQs ({100f * Ends(longDirty, FightEnding.Disqualification):0}%)",
                  A(dirty, f => S0(f).Warnings) > 0.5f && A(dirty, f => S0(f).PointsDeducted) > 0.8f && Ends(longDirty, FightEnding.Disqualification) > 0.03f && Ends(longDirty, FightEnding.Disqualification) < 0.6f);
            static int Docked(Fight f) => f.M.Events.Count(e => e.Type == PunchEventType.PointDeducted && e.Fighter == 0 && e.Round <= f.M.RoundScores.Count);
            check($"points off show on the cards ({dirty.Sum(Docked)} points docked in scored rounds)",
                  dirty.Sum(Docked) > 0 && dirty.All(f => f.M.RoundScores.Sum(c => c[0]) <= f.M.RoundScores.Count * 10 - Docked(f)));

            // Each foul does its job.
            var low = Fights(O(o => { o.Dirty = DirtyLevel.Dirty; o.Foul = FoulKind.LowBlow; o.Target = Target.Body; }));
            var body = Fights(O(o => o.Target = Target.Body));
            float lowDrain = A(low, f => S1(f).StaminaDrainedByBody), bodyDrain = A(body, f => S1(f).StaminaDrainedByBody);
            check($"'go low': low blows ({A(low, f => (float)S0(f).FoulsThrown[(int)FoulKind.LowBlow]):0.0} a fight) and they take his gas (drained {lowDrain:0} vs {bodyDrain:0} going to the body clean)",
                  A(low, f => (float)S0(f).FoulsThrown[(int)FoulKind.LowBlow]) > 3f && lowDrain > bodyDrain);
            var butt = Fights(O(o => { o.Dirty = DirtyLevel.Dirty; o.Foul = FoulKind.Headbutt; o.Range = RangePref.Inside; }));
            check($"'use your head': headbutts ({A(butt, f => (float)S0(f).FoulsThrown[(int)FoulKind.Headbutt]):0.0} a fight) open cuts ({A(butt, f => S1(f).Cuts):0.00})",
                  A(butt, f => (float)S0(f).FoulsThrown[(int)FoulKind.Headbutt]) > 1.5f && A(butt, f => S1(f).Cuts) > 0.5f);
            float stopped = butt.Count(f => f.M.Result.Ending == FightEnding.Disqualification || f.M.Result.Ending == FightEnding.NoContest || f.M.Result.Ending == FightEnding.TechnicalDecision
                                            || (f.M.Result.Ending == FightEnding.TechnicalKnockOut && f.M.Events.Any(e => e.Type == PunchEventType.DoctorCheck && e.Value > 0f)));
            check($"bad cuts bring the doctor ({A(butt, f => S1(f).DoctorChecks):0.00} looks a fight) and some fights end on them ({stopped} of {butt.Count})",
                  A(butt, f => S1(f).DoctorChecks) > 0.2f && stopped >= 2);
            bool ncEarly = butt.Where(f => f.M.Result.Ending == FightEnding.NoContest).All(f => f.M.Result.Round <= Math.Max(1, (int)(f.M.RoundsTotal * f.M.Config.NoContestFraction)));
            bool tdLate = butt.Where(f => f.M.Result.Ending == FightEnding.TechnicalDecision).All(f => f.M.Result.Round > Math.Max(1, (int)(f.M.RoundsTotal * f.M.Config.NoContestFraction)));
            check("an accidental-cut stoppage is no contest early and goes to the cards later", ncEarly && tdLate);
            var hold = Fights(O(o => { o.Dirty = DirtyLevel.Dirty; o.Foul = FoulKind.HoldHit; o.Aggression = Aggression.Survive; o.Focus = Focus.ClinchWhenHurt; }), O(o => o.Aggression = Aggression.Pressure));
            check($"'hold and hit': free shots in the clinch ({A(hold, f => (float)S0(f).FoulsThrown[(int)FoulKind.HoldHit]):0.0} a fight)", A(hold, f => (float)S0(f).FoulsThrown[(int)FoulKind.HoldHit]) > 1f);
            var late = Fights(O(o => { o.Dirty = DirtyLevel.Dirty; o.Foul = FoulKind.Late; o.Range = RangePref.Inside; }));
            float lateN = A(late, f => (float)S0(f).FoulsThrown[(int)FoulKind.Late]), lateSeen = A(late, f => (float)S0(f).FoulsSeen[(int)FoulKind.Late]);
            check($"late shots ({lateN:0.0} a fight) are nearly always seen ({100f * lateSeen / MathF.Max(0.01f, lateN):0}%)", lateN > 0.25f && lateSeen >= lateN * 0.8f); // fewer bells in a fight with heavy hands (was > 0.5)
            var duckers = Fights(O(o => { o.Dirty = DirtyLevel.Dirty; o.Foul = FoulKind.Rabbit; o.Range = RangePref.Inside; }), O(o => o.Head = HeadMove.Weave));
            check($"'back of the head' on a weaver: rabbit punches ({A(duckers, f => (float)S0(f).FoulsThrown[(int)FoulKind.Rabbit]):0.0} a fight)", A(duckers, f => (float)S0(f).FoulsThrown[(int)FoulKind.Rabbit]) > 1f);
            check($"a seen low blow, headbutt or rabbit punch stops the clock for the fouled man ({A(dirty, f => S1(f).TimeOuts):0.0} time outs a fight)",
                  A(dirty, f => S1(f).TimeOuts) > 0.5f && dirty.All(f => f.M.Result.Ending != FightEnding.Decision || f.M.Events.Count(e => e.Type == PunchEventType.RoundEnd) == f.M.RoundsTotal));

            // The ref's way.
            var strict = Fights(O(o => o.Dirty = DirtyLevel.Dirty), null, RefKind.Strict);
            var lenient = Fights(O(o => o.Dirty = DirtyLevel.Dirty), null, RefKind.LetsThemFight);
            float sSeen = A(strict, f => S0(f).TotalSeen) / MathF.Max(0.01f, A(strict, f => S0(f).TotalFouls));
            float lSeen = A(lenient, f => S0(f).TotalSeen) / MathF.Max(0.01f, A(lenient, f => S0(f).TotalFouls));
            float sMissed = A(strict, f => S0(f).TotalFouls - S0(f).TotalSeen), lMissed = A(lenient, f => S0(f).TotalFouls - S0(f).TotalSeen);
            check($"a strict ref sees more ({100f * sSeen:0}% vs {100f * lSeen:0}%) and lets fewer fouls slide ({sMissed:0.0} a fight vs {lMissed:0.0} for one who lets them fight)",
                  sSeen > lSeen + 0.1f && sMissed < lMissed);
            var koS = Fights(O(o => { o.Aggression = Aggression.AllOut; o.Focus = Focus.GoForKO; }), null, RefKind.Strict);
            var koL = Fights(O(o => { o.Aggression = Aggression.AllOut; o.Focus = Focus.GoForKO; }), null, RefKind.LetsThemFight);
            float stopS = A(koS, f => Events(f, PunchEventType.RefStoppage)), stopL = A(koL, f => Events(f, PunchEventType.RefStoppage));
            var plainStops = Fights(O());
            float stopP = A(plainStops, f => Events(f, PunchEventType.RefStoppage));
            check($"ref stoppages are rare and only for a man who can't go on (KO hunter: {stopS:0.00} a fight with a strict ref, {stopL:0.00} with a lenient one; ordinary fights {stopP:0.00})",
                  stopS > 0f && stopS < 0.2f && stopS >= stopL && stopP < 0.05f
                  && koS.Concat(koL).Concat(plainStops).SelectMany(f => f.M.Events.Where(e => e.Type == PunchEventType.RefStoppage).Select(e => (x: f.M.Fighters[e.Fighter], max: f.M.Config.MaxHealth))).All(t => t.x.Health < 0.4f * t.max));
            var clinchS = Fights(O(o => { o.Aggression = Aggression.Survive; o.Focus = Focus.ClinchWhenHurt; }), O(o => o.Aggression = Aggression.Pressure), RefKind.Strict);
            var clinchL = Fights(O(o => { o.Aggression = Aggression.Survive; o.Focus = Focus.ClinchWhenHurt; }), O(o => o.Aggression = Aggression.Pressure), RefKind.LetsThemFight);
            float holdS = A(clinchS, f => (float)S0(f).FoulsSeen[(int)FoulKind.Holding]), holdL = A(clinchL, f => (float)S0(f).FoulsSeen[(int)FoulKind.Holding]);
            check($"holding on too often gets called, by a strict ref more ({holdS:0.00} vs {holdL:0.00} a fight)", holdS > holdL);
            check("the ref picked from the seed varies, and the copies agree",
                  Enumerable.Range(1, 30).Select(PunchReferee.KindFor).Distinct().Count() == 3 && PunchReferee.KindFor(12345) == PunchReferee.KindFor(12345));

            // Working the ref.
            int right = 0, rightTotal = 0, warned = 0, pointed = 0;
            float watchMissed = 0f, plainMissed = 0f;
            for (int s = 1; s <= 30; s++)
            {
                // Blue fouls sneakily; red's corner complains right after each foul it sees.
                var m = new PunchMatch(new PunchConfig(), s * 31, O(), O(o => o.Dirty = DirtyLevel.Sneaky));
                int seenAt = 0;
                m.RunToEnd(null, x =>
                {
                    for (; seenAt < x.Events.Count; seenAt++)
                        if (x.Events[seenAt].Type == PunchEventType.Foul && x.Events[seenAt].Fighter == 1)
                            x.GiveOrders(0, O(o => o.Complain = (FoulKind)(int)x.Events[seenAt].Value), out _);
                });
                right += m.Fighters[0].Stats.ComplaintsUpheld; rightTotal += m.Fighters[0].Stats.Complaints;
                watchMissed += m.Fighters[1].Stats.TotalFouls - m.Fighters[1].Stats.TotalSeen;
                var p = new PunchMatch(new PunchConfig(), s * 31, O(), O(o => o.Dirty = DirtyLevel.Sneaky));
                p.RunToEnd();
                plainMissed += p.Fighters[1].Stats.TotalFouls - p.Fighters[1].Stats.TotalSeen;
                // A corner that whines every few seconds about nothing.
                var w = new PunchMatch(new PunchConfig(), s * 31, O(), O());
                w.RunToEnd(null, x => { if (x.Tick % (int)(x.Config.TickRate * 6) == 0) x.GiveOrders(0, O(o => o.Complain = FoulKind.LowBlow), out _); });
                if (w.Fighters[0].Stats.CornerWarnings > 0) warned++;
                if (w.Fighters[0].Stats.PointsDeducted > 0) pointed++;
            }
            check($"a right complaint is upheld ({right} of {rightTotal}) and the ref watches him: he gets away with fewer ({watchMissed / 30f:0.0} a fight vs {plainMissed / 30f:0.0})",
                  rightTotal > 0 && right >= rightTotal * 0.8f && watchMissed < plainMissed);
            check($"whining about nothing gets the corner warned ({warned} of 30) and then a point off ({pointed} of 30)", warned >= 25 && pointed >= 15);

            // Rivals.
            var kettle = PunchOpponents.ById("kettle");
            var vsK = Fights(O(), kettle.RoundPlans[0].Clone(), RefKind.Fair, kettle);
            check($"Mo Kettle fights dirty by nature ({A(vsK, f => S1(f).TotalFouls):0.0} fouls a fight) but eases off before a DQ ({vsK.Count(f => f.M.Result.Ending == FightEnding.Disqualification && f.M.Result.Winner == 0)} of {vsK.Count})",
                  A(vsK, f => S1(f).TotalFouls) > 1f && vsK.Count(f => f.M.Result.Ending == FightEnding.Disqualification && f.M.Result.Winner == 0) <= vsK.Count / 5);

            // Online copies.
            bool same = true;
            for (int s = 1; s <= 6 && same; s++)
            {
                var a = new PunchMatch(new PunchConfig(), s * 77, O(o => o.Dirty = DirtyLevel.Dirty), O(o => o.Dirty = DirtyLevel.Sneaky), false, "A", "B", null, null, PunchReferee.KindFor(s));
                for (int t = 0; t < 1500 && !a.IsOver; t++) { if (a.Phase == PunchPhase.BetweenRounds) a.StartNextRound(); else a.Step(); }
                var b = new PunchMatch(new PunchConfig(), s * 77, O(o => o.Dirty = DirtyLevel.Dirty), O(o => o.Dirty = DirtyLevel.Sneaky), false, "A", "B", null, null, PunchReferee.KindFor(s));
                using (var ms = new MemoryStream())
                {
                    var bw = new BinaryWriter(ms); a.WriteState(bw); bw.Flush(); ms.Position = 0; b.ReadState(new BinaryReader(ms));
                }
                for (int t = 0; t < 3000 && !a.IsOver; t++)
                {
                    if (a.Phase == PunchPhase.BetweenRounds) { a.StartNextRound(); b.StartNextRound(); } else { a.Step(); b.Step(); }
                    if (a.StateHash() != b.StateHash()) { same = false; break; }
                }
            }
            check("the state snapshot carries the ref, cuts, warnings and fouls (a loaded copy plays on identically)", same);
        }
    }
}
