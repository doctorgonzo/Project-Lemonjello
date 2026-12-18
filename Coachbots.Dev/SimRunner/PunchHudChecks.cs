using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch!'s HUD and screens (phase 3), the engine-free part: the numbers the screens show are read from the event
    /// log, so they must agree with the sim's own counters; the orders card and the result headline say the right thing.
    /// </summary>
    internal static class PunchHudChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine();
            Console.WriteLine("=== Punch!: HUD and screens ===");
            Lines(check);
            Chips(check);
            Cooldown(check);
            Headlines(check);
        }

        private static PunchMatch Fight(int seed, PunchOrders a = null, PunchOrders b = null, bool title = false)
        {
            var m = new PunchMatch(new PunchConfig(), seed, a ?? new PunchOrders(), b ?? new PunchOrders(), title, "Ace", "Brick");
            m.RunToEnd();
            return m;
        }

        private static void Lines(Action<string, bool> check)
        {
            int bad = 0, sumBad = 0, fights = 30;
            for (int seed = 1; seed <= fights; seed++)
            {
                PunchMatch m = Fight(seed, seed % 3 == 0 ? new PunchOrders { Target = Target.Body } : null);
                FighterLine[] all = PunchReport.Lines(m.Events);
                for (int i = 0; i < 2; i++)
                {
                    FighterStats s = m.Fighters[i].Stats;
                    FighterLine l = all[i];
                    if (l.Thrown != s.Thrown || l.Landed != s.Landed || l.Blocked != s.Blocked || l.Counters != s.Countered
                        || l.Evaded != s.Slipped + s.Ducked + s.SteppedBack + s.Weaved || l.Parried != s.Parried || l.HaymakersLanded != s.HaymakersLanded || l.Haymakers != s.HaymakersThrown || all[1 - i].KnockdownsScored != s.Knockdowns
                        || Math.Abs(l.Damage - (s.DamageDealtHead + s.DamageDealtBody)) > 0.01f
                        || !l.ThrownByType.SequenceEqual(s.ThrownByType))
                        bad++;
                }
                // Round lines add up to the fight's.
                var sum = new[] { new FighterLine(), new FighterLine() };
                for (int r = 1; r <= m.Round; r++)
                {
                    FighterLine[] rl = PunchReport.Lines(m.Events, r);
                    for (int i = 0; i < 2; i++) { sum[i].Thrown += rl[i].Thrown; sum[i].Landed += rl[i].Landed; sum[i].KnockdownsScored += rl[i].KnockdownsScored; }
                }
                for (int i = 0; i < 2; i++)
                    if (sum[i].Thrown != all[i].Thrown || sum[i].Landed != all[i].Landed || sum[i].KnockdownsScored != all[i].KnockdownsScored) sumBad++;
            }
            check($"punch hud: fight lines read from the events match the sim's own counters ({fights} fights, {bad} off)", bad == 0);
            check($"punch hud: the rounds' lines add up to the whole fight ({sumBad} off)", sumBad == 0);

            PunchMatch body = Fight(7, new PunchOrders { Target = Target.Body, Range = RangePref.Inside });
            FighterLine[] bl = PunchReport.Lines(body.Events);
            check($"punch hud: body work shows up as body shots landed ({bl[0].BodyLanded} body / {bl[0].HeadLanded} head)", bl[0].BodyLanded > bl[0].HeadLanded);
        }

        private static void Chips(Action<string, bool> check)
        {
            List<string> d = PunchReport.OrderChips(new PunchOrders());
            check($"punch hud: default orders show just guard and aggression ({string.Join(" · ", d)})",
                  d.Count == 2 && d[0] == "GUARD NORMAL" && d[1] == "STEADY");

            var full = new PunchOrders { Guard = Guard.High, Aggression = Aggression.Patient, Target = Target.Body, Range = RangePref.Outside, Tempo = Tempo.Busy, Focus = Focus.CounterRight, GetUpAtCount = 8 };
            List<string> f = PunchReport.OrderChips(full);
            check($"punch hud: every order shows on the card ({PunchReport.OrdersCard(full)})",
                  f.SequenceEqual(new[] { "GUARD HIGH", "PATIENT", "BODY", "OUTSIDE", "BUSY", "COUNTER THE RIGHT", "UP AT 8" }));

            List<string> rough = PunchReport.OrderChips(new PunchOrders { Dirty = DirtyLevel.Dirty, Foul = FoulKind.LowBlow, Showboat = true });
            check($"punch hud: dirty and showboating orders are on the card too ({string.Join(" · ", rough)})", rough.Contains("FIGHT DIRTY: LOW BLOWS") && rough.Contains("SHOWBOAT"));
            // What his body won't do is marked, and only that.
            var spent = new PunchMatch(new PunchConfig(), 3, new PunchOrders { Guard = Guard.High, Tempo = Tempo.Busy, Target = Target.Body }, new PunchOrders());
            List<(string text, bool able)> fresh = PunchReport.CardChips(spent, 0);
            spent.Fighters[0].Stamina = 5f;
            List<(string text, bool able)> tired = PunchReport.CardChips(spent, 0);
            check($"punch hud: with no gas left BUSY is struck out, and nothing else is ({string.Join(" · ", tired.Select(c => c.able ? c.text : "(" + c.text + ")"))})",
                fresh.All(c => c.able) && tired.Where(c => !c.able).Select(c => c.text).SequenceEqual(new[] { "BUSY" }));

            // Every value of every field makes a chip that fits on the card.
            var chips = new List<string>();
            foreach (Guard g in Enum.GetValues(typeof(Guard))) chips.AddRange(PunchReport.OrderChips(new PunchOrders { Guard = g }));
            foreach (Aggression a in Enum.GetValues(typeof(Aggression))) chips.AddRange(PunchReport.OrderChips(new PunchOrders { Aggression = a }));
            foreach (Target t in Enum.GetValues(typeof(Target))) chips.AddRange(PunchReport.OrderChips(new PunchOrders { Target = t }));
            foreach (Focus x in Enum.GetValues(typeof(Focus))) chips.AddRange(PunchReport.OrderChips(new PunchOrders { Focus = x }));
            bool focusNamed = Enum.GetValues(typeof(Focus)).Cast<Focus>().All(x => x == Focus.None || PunchReport.FocusName(x) != null);
            int longest = chips.Max(c => c.Length);
            check($"punch hud: every focus has a name and every chip is short (longest {longest} chars)", focusNamed && longest <= 20);
        }

        private static void Cooldown(Action<string, bool> check)
        {
            var m = new PunchMatch(new PunchConfig(), 3, new PunchOrders(), new PunchOrders());
            for (int i = 0; i < 120; i++) m.Step();
            float before = PunchReport.CooldownLeft(m, 0);
            m.GiveOrders(0, new PunchOrders { Guard = Guard.High }, out _);
            float after = PunchReport.CooldownLeft(m, 0);
            for (int i = 0; i < 90; i++) m.Step();
            float half = PunchReport.CooldownLeft(m, 0);
            for (int i = 0; i < 100; i++) m.Step();
            float done = PunchReport.CooldownLeft(m, 0);
            bool refusedWhileCooling = true;
            var m2 = new PunchMatch(new PunchConfig(), 3, new PunchOrders(), new PunchOrders());
            m2.GiveOrders(0, new PunchOrders(), out _);
            for (int i = 0; i < 30; i++) m2.Step();
            if (PunchReport.CooldownLeft(m2, 0) > 0f && m2.GiveOrders(0, new PunchOrders(), out _)) refusedWhileCooling = false;
            check($"punch hud: the cooldown ring runs 3 s from an order to zero ({before:0.0} → {after:0.0} → {half:0.0} → {done:0.0}) and matches what the fighter accepts",
                  before == 0f && Math.Abs(after - 3f) < 0.01f && Math.Abs(half - 1.5f) < 0.05f && done == 0f && refusedWhileCooling);
        }

        private static void Headlines(Action<string, bool> check)
        {
            int ko = 0, dec = 0, bad = 0;
            for (int seed = 1; seed <= 60; seed++)
            {
                // Fights with corners: without them heavy hands (2026-12-17) leave no decisions to read.
                PunchMatch m = PunchOdds.Play(new FightSpec { Seed = seed, Names = new[] { "Ace", "Brick" }, Styles = new[] { PunchStyle.Standard, PunchStyle.Standard } }, null, 0);
                string h = PunchReport.Headline(m), d = PunchReport.HeadlineDetail(m);
                PunchResult r = m.Result;
                bool ok = r.Winner < 0 ? h == "DRAW" : h.StartsWith(m.Fighters[r.Winner].Name.ToUpperInvariant());
                if (r.Ending == FightEnding.KnockOut) { ko++; ok &= h.Contains("KNOCKOUT") && d.StartsWith("ROUND " + r.Round); }
                else if (r.Ending == FightEnding.TechnicalKnockOut) { ko++; ok &= h.Contains("TKO"); }
                else { dec++; ok &= d.Contains($"{r.Points[0]}-{r.Points[1]}"); }
                if (!ok) bad++;
            }
            check($"punch hud: the result headline names the winner and how ({ko} stoppages, {dec} decisions, {bad} wrong)", bad == 0 && ko > 0 && dec > 0);

            var fresh = new PunchFighter(0, "X", new PunchConfig(), new PunchOrders());
            string none = PunchReport.Injuries(fresh);
            fresh.Eye[0] = 0.8f; fresh.Ribs[1] = 0.4f;
            string hurt = PunchReport.Injuries(fresh);
            check($"punch hud: injuries read worst first (\"{none}\" / \"{hurt}\")", none == "NO REAL DAMAGE" && hurt == "LEFT EYE SHUT  ·  RIGHT RIBS BRUISED");
        }
    }
}
