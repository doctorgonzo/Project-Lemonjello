using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Coach;
using Coachbots.Salvo;
using Coachbots.Salvo.Samples;

namespace Coachbots.Dev
{
    /// <summary>SALVO step 3: the AI gunner crew, tested with the fake translator only (no Claude calls).</summary>
    public static class SalvoCrewChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== SALVO gunner crew (fake translator)");
            PromptChecks(check);
            ParseChecks(check);
            DescribeChecks(check);
            FakeChecks(check);
            DeskChecks(check);
            CrewChecks(check).GetAwaiter().GetResult();
            PlayedSeries(check).GetAwaiter().GetResult();
        }

        private sealed class Skipper : ISalvoGunner
        {
            public void OnRoundStart(SalvoRoundInfo info) { }
            public SalvoOrder OnVolley(ISalvoView view) => SalvoOrder.Skip;
        }

        private static bool Near(float a, float b) => MathF.Abs(a - b) < 0.01f;

        private static SalvoTranslationRequest Req(string words, float angle = 45f, float power = 50f, SalvoGunnerPersonality p = SalvoGunnerPersonality.NervousRookie) =>
            new SalvoTranslationRequest { Words = words, Aim = new SalvoAim(angle, power), Personality = p };

        // ------------------------------------------------------------ prompt and parsing

        private static void PromptChecks(Action<string, bool> check)
        {
            check("four gunners with distinct names, blurbs and prompt keys",
                SalvoGunners.All.Length == 4 && SalvoGunners.All.Select(SalvoGunners.Title).Distinct().Count() == 4
                && SalvoGunners.All.Select(SalvoGunners.Key).Distinct().Count() == 4 && SalvoGunners.All.All(g => SalvoGunners.Blurb(g).Length > 10));
            string sys = SalvoGunnerTranslator.SystemPrompt;
            check("the gunner prompt covers every personality, the order sizes and the JSON answer",
                SalvoGunners.All.All(g => sys.Contains(SalvoGunners.Key(g))) && sys.Contains("2 degrees or 3%") && sys.Contains("5 degrees or 8%")
                && sys.Contains("12 degrees or 20%") && sys.Contains("\"angle\"") && sys.Contains("\"reply\""));
        }

        private static void ParseChecks(Action<string, bool> check)
        {
            bool ok = SalvoGunnerTranslator.Parse("Roger! {\"angle\": 52.5, \"power\": \"63\", \"reply\": \"On it, boss.\"}", 45f, 50f, out float a, out float p, out string r);
            check("parse: reads angle, power (number or string) and the reply", ok && Near(a, 52.5f) && Near(p, 63f) && r == "On it, boss.");
            SalvoGunnerTranslator.Parse("{\"angle\": 400, \"power\": -5}", 45f, 50f, out a, out p, out _);
            check("parse: out-of-range values are clamped", a == 180f && p == 0f);
            SalvoGunnerTranslator.Parse("{\"reply\": \"Say again?\", \"angle\": \"steep\"}", 45f, 50f, out a, out p, out r);
            check("parse: missing or unreadable values keep the current aim", a == 45f && p == 50f && r == "Say again?");
            check("parse: no JSON at all is a failure", !SalvoGunnerTranslator.Parse("I can't do that.", 45f, 50f, out _, out _, out _) && !SalvoGunnerTranslator.Parse("{oops", 45f, 50f, out _, out _, out _));
            SalvoGunnerTranslator.Parse("{\"reply\": \"" + new string('x', 400) + "\"}", 45f, 50f, out _, out _, out r);
            check("parse: an overlong reply is cut to 140 characters", r.Length == 140);
        }

        private static void DescribeChecks(Action<string, bool> check)
        {
            var req = new SalvoTranslationRequest
            {
                Personality = SalvoGunnerPersonality.CockyAce, Words = "a \"bit\" more power", CannonName = "Red", Aim = new SalvoAim(45f, 60f),
                Item = SalvoItem.Heavy, Wind = -3.5f, MyX = 600f, MyY = 280f, Turn = 3, HasLastShot = true,
                LastShot = new SalvoShotReport(2, SalvoOrder.Shot(45f, 60f), 2f, SalvoShotOutcome.Landed, new Vec2(1310f, 240f), -1),
                Others = new[] { new SalvoRadioContact("Blue", 1500f, 300f, 70f, true, false), new SalvoRadioContact("Green", 2000f, 300f, 0f, false, true) },
            };
            string d = SalvoRadioText.Describe(req);
            check("the message names the gunner, aim, weapon and wind direction",
                d.Contains("Gunner: cocky_ace") && d.Contains("angle 45, power 60%") && d.Contains("Weapon loaded: Heavy") && d.Contains("-3.5 (blowing to the left)"));
            check("it says where the last shot came down and how far from the nearest enemy",
                d.Contains("came down at x 1310 (710 to our right)") && d.Contains("nearest enemy there: Blue, 190 to the left of it"));
            check("it lists the other cannons and quotes the words safely",
                d.Contains("Blue (enemy) at x 1500, health 70") && d.Contains("Green (ally), knocked out") && d.EndsWith("The commander says: \"a 'bit' more power\""));
            req.HasLastShot = false;
            check("before any shot: 'none yet'", SalvoRadioText.Describe(req).Contains("Last shot: none yet"));
            req.HasLastShot = true;
            req.LastShot = new SalvoShotReport(2, SalvoOrder.Shot(45f, 60f), 2f, SalvoShotOutcome.Smothered, new Vec2(600f, 290f), -1);
            string sm = SalvoRadioText.Describe(req);
            req.LastShot = new SalvoShotReport(2, SalvoOrder.Shot(45f, 100f), 2f, SalvoShotOutcome.OffMap, new Vec2(2399.5f, 500f), -1);
            check("smothered and off-map shots are described", sm.Contains("burst in the dirt over us") && SalvoRadioText.Describe(req).Contains("off the right edge"));
        }

        private static void FakeChecks(Action<string, bool> check)
        {
            SalvoAim A(string w, float angle = 45f, float power = 50f, SalvoGunnerPersonality p = SalvoGunnerPersonality.NervousRookie) =>
                FakeSalvoTranslator.Translate(Req(w, angle, power, p)).Aim;
            check("fake: 'more power' +8, 'a bit more power' +3, 'a lot more power' +20",
                Near(A("more power").Power, 58f) && Near(A("a bit more power").Power, 53f) && Near(A("a lot more power").Power, 70f));
            check("fake: the cocky ace rounds up, the officer goes small on vague orders",
                Near(A("a bit more power", p: SalvoGunnerPersonality.CockyAce).Power, 54.5f) && Near(A("more power", p: SalvoGunnerPersonality.ByTheBook).Power, 54f));
            check("fake: exact numbers are taken as given", Near(A("power 72").Power, 72f) && Near(A("make it 30 degrees").Angle, 30f));
            check("fake: 'higher' steepens toward 90 whichever way it faces", Near(A("higher").Angle, 50f) && Near(A("higher", 135f).Angle, 130f) && Near(A("lower", 135f).Angle, 140f));
            check("fake: answers stay in range and 'fail' fails", A("a lot more power", power: 95f).Power == 100f && !FakeSalvoTranslator.Translate(Req("please fail")).Ok);
        }

        // ------------------------------------------------------------ the order desk

        private static SalvoTranslation Ok(float angle, float power) => new SalvoTranslation { Ok = true, Aim = new SalvoAim(angle, power), Reply = "copy" };

        private static void DeskChecks(Action<string, bool> check)
        {
            var d = new SalvoOrderDesk(4, 10f, 4f);
            d.Open(100f);
            int t0 = d.Submit(0, 103f);
            int t1 = d.Submit(1, 109.9f);
            int t2 = d.Submit(2, 104f);
            check("orders before the clock ends are taken, after it they aren't", t0 > 0 && t1 > 0 && t2 > 0 && d.Submit(3, 110.1f) == 0);
            d.Complete(t0, Ok(50f, 70f));
            d.PickItem(0, SalvoItem.Heavy);
            check("not ready before the clock ends", !d.ReadyToFire(109f));
            check("at the buzzer it waits for translations still coming back", !d.ReadyToFire(110f) && d.Pending(1) && !d.ReadyToFire(113.9f));
            d.Complete(t2, SalvoTranslation.Failed("nope"));
            d.Complete(t1, Ok(120f, 40f));
            check("once every translation is back it's ready (inside the grace)", d.ReadyToFire(111f));
            SalvoDeskResult[] r = d.Close();
            check("translated orders fire with the picked weapon", r[0].Outcome == SalvoDeskOutcome.Fired && r[0].Order.Item == SalvoItem.Heavy && r[0].Order.Power == 70f
                && r[1].Outcome == SalvoDeskOutcome.Fired && r[1].Order.Angle == 120f);
            check("a failed translation skips; silence skips", r[2].Outcome == SalvoDeskOutcome.Failed && !r[2].Order.Fire && r[3].Outcome == SalvoDeskOutcome.Silent && !r[3].Order.Fire);

            d.Open(200f);
            int late = d.Submit(0, 209f);
            check("a translation still out fires anyway at the end of the 4 s grace", !d.ReadyToFire(213.9f) && d.ReadyToFire(214f));
            r = d.Close();
            check("...and that shot is skipped as late, its answer ignored", r[0].Outcome == SalvoDeskOutcome.Late && !d.Complete(late, Ok(1f, 1f)));
            check("the picked weapon carries over to the next volley", d.ItemOf(0) == SalvoItem.Heavy);

            d.Open(300f);
            int first = d.Submit(0, 301f), second = d.Submit(0, 305f);
            d.Complete(second, Ok(60f, 60f));
            bool oldIgnored = !d.Complete(first, Ok(10f, 10f));
            r = d.Close();
            check("the latest order counts; an earlier one's answer is ignored", oldIgnored && r[0].Order.Angle == 60f);

            d.Open(400f);
            d.PickItem(0, SalvoItem.Basic);
            d.Complete(d.Submit(0, 401f), Ok(55f, 65f));
            d.Complete(d.Submit(0, 402f), SalvoTranslation.Failed("static"));
            bool failedNotIn = !d.IsIn(0);
            d.PickItem(1, SalvoItem.Digout);
            bool actionIn = d.IsIn(1) && d.HasOrder(1);
            d.Hold(2, true);
            check("someone mid-sentence at the buzzer gets a moment longer; the others don't", d.CanSubmit(2, 411f) && !d.CanSubmit(2, 411.6f) && !d.CanSubmit(0, 410.1f) && !d.ReadyToFire(411f) && d.ReadyToFire(411.6f));
            r = d.Close();
            check("when a second order fails, the one already answered still fires", failedNotIn && r[0].Outcome == SalvoDeskOutcome.Fired && r[0].Order.Power == 65f);
            check("a digout, repair kit or dirt wall picked is an order without words", actionIn && r[1].Outcome == SalvoDeskOutcome.Fired && r[1].Order.Item == SalvoItem.Digout && r[1].Translation == null);
        }

        // ------------------------------------------------------------ crew on a real series

        private static async Task CrewChecks(Action<string, bool> check)
        {
            float now = 0f;
            var players = new[]
            {
                new SalvoPlayer { Name = "Red", Personality = SalvoGunnerPersonality.CockyAce },
                new SalvoPlayer { Name = "Blue", Personality = SalvoGunnerPersonality.ByTheBook },
                new SalvoPlayer { Name = "Bot", Gunner = new Bracketer() },
            };
            var s = new SalvoSeries(new SalvoConfig { BestOf = 3, ShotClockSeconds = 10f }, 31, players); // the times below are written for a 10 s clock
            var fake = new FakeSalvoTranslator();
            var crew = new SalvoCrew(s, fake, () => now);
            long tokens = 0;
            crew.Translated += (p, t) => tokens += t.InputTokens + t.OutputTokens;
            check("crew members only for human players, with their picked gunners",
                crew.Members[0].Personality == SalvoGunnerPersonality.CockyAce && crew.Members[1].Personality == SalvoGunnerPersonality.ByTheBook && crew.Members[2] == null);

            s.Buy(0, SalvoItem.Heavy);
            s.StartRound();
            crew.OpenVolley();
            SalvoAim start = crew.Members[0].Aim;
            SalvoAim expect = SalvoCrew.StartingAim(s.Match, 0);
            check($"each gunner starts the round at 45 degrees toward the nearest enemy, 50% ({start})", start.Power == 50f && start.Angle == expect.Angle && (start.Angle == 45f || start.Angle == 135f));
            now = 3f;
            bool said = await crew.SayAsync(0, "a lot more power");
            crew.PickItem(0, SalvoItem.Heavy);
            now = 9f;
            check("not ready to fire before the 10 s clock ends", !crew.ReadyToFire());
            now = 10f;
            check("at the buzzer with every answer back: ready", said && crew.ReadyToFire());
            SalvoOrder[] orders = crew.CloseVolley();
            check("the cocky ace's 'a lot more power' becomes +30%, fired with the heavy shell",
                orders[0].Fire && Near(orders[0].Power, 80f) && orders[0].Item == SalvoItem.Heavy && crew.Members[0].LastReply.StartsWith("Copy"));
            check("a silent human skips; the computer slot is left to its gunner", !orders[1].Fire && crew.LastResults[1].Outcome == SalvoDeskOutcome.Silent && crew.LastResults[2] == null);
            s.PlayVolley(orders);
            check("the volley fired: the human's shell and the computer gunner's",
                s.Match.Events.Count(e => e.Type == SalvoEventType.Launched && e.Cannon == 0 && e.Item == SalvoItem.Heavy) == 1
                && s.Match.Events.Any(e => e.Type == SalvoEventType.Launched && e.Cannon == 2) && !s.Match.Events.Any(e => e.Type == SalvoEventType.Launched && e.Cannon == 1));

            now = 20f;
            crew.OpenVolley();
            SalvoTranslationRequest req = crew.BuildRequest(0, "same again");
            check("the next request carries the aim, the last shot and the new wind",
                Near(req.Aim.Power, 80f) && req.HasLastShot && req.LastShot.Order.Item == SalvoItem.Heavy && req.Wind == s.Match.Wind && req.Others.Count == 2 && req.Turn == 2);
            now = 22f;
            await crew.SayAsync(0, "same again");
            now = 30f;
            orders = crew.CloseVolley();
            check("'same again' keeps the aim; the used-up heavy shell falls back to basic", Near(orders[0].Power, 80f) && orders[0].Item == SalvoItem.Basic);
            s.PlayVolley(orders);

            now = 40f;
            crew.OpenVolley();
            now = 50.5f;
            check("words after the buzzer are dropped", !await crew.SayAsync(1, "more power") && crew.ReadyToFire());
            crew.CloseVolley();

            now = 60f;
            crew.OpenVolley();
            fake.DelayMs = 400;
            now = 61f;
            Task<bool> slow = crew.SayAsync(1, "power 90");
            now = 70f;
            bool waiting = !crew.ReadyToFire();
            now = 74f;
            bool fires = crew.ReadyToFire();
            orders = crew.CloseVolley();
            await slow;
            fake.DelayMs = 0;
            check("a translation still out after the 4 s grace: the volley fires without that shot",
                waiting && fires && !orders[1].Fire && crew.LastResults[1].Outcome == SalvoDeskOutcome.Late && crew.Members[1].Aim.Power != 90f);
            check("every translation, late ones included, is reported for cost accounting", tokens == 3 * (FakeSalvoTranslator.FakeInputTokens + FakeSalvoTranslator.FakeOutputTokens));

            // Orders in one volley add up, and the volley fires once everyone's is in.
            now = 80f;
            crew.OpenVolley();
            float p0 = crew.Members[0].Aim.Power, a0 = crew.Members[0].Aim.Angle;
            await crew.SayAsync(0, "more power");
            float p1 = crew.AimOf(0).Power;
            await crew.SayAsync(0, "a bit higher");
            SalvoAim both = crew.AimOf(0);
            check($"a second order builds on the first ({p0:0}% {a0:0}deg, then {both})", p1 > p0 && both.Power == p1 && both.Angle != a0 && crew.Members[0].Said == "more power. a bit higher");
            bool notYet = !crew.AllIn() && !crew.ReadyToFire();
            fake.DelayMs = 60;
            Task<bool> one = crew.SayAsync(1, "power 40");
            Task<bool> two = crew.SayAsync(1, "90 degrees");
            bool outStill = !crew.AllIn();
            await one; await two;
            fake.DelayMs = 0;
            check("an order said while the last is still out goes to the gunner with it: neither is lost", crew.AimOf(1).Power == 40f && crew.AimOf(1).Angle == 90f && outStill);
            now = 82f;
            bool settling = crew.AllIn() && !crew.ReadyToFire();
            now = 83f;
            await crew.SayAsync(0, "fire");
            now = 84.5f;
            bool again = !crew.ReadyToFire() && !crew.ReadyToFire();
            now = 86.6f;
            check("with everyone's order in, the volley fires after 2 quiet seconds, and another word starts them again", notYet && settling && again && crew.ReadyToFire() && now < crew.Desk.ClockEndsAt);
            orders = crew.CloseVolley();
            check("...and fires what the orders add up to", orders[0].Power == both.Power && orders[0].Angle == both.Angle);
            now = 90f;
            crew.OpenVolley();
            await crew.SayAsync(0, "same again");
            check("a player who isn't here isn't waited for", !crew.AllIn() && crew.AllIn(p => p == 1));
            crew.CloseVolley();

            // Next round: aims reset.
            s.Match.Cannons[1].Health = 1f; s.Match.Cannons[2].Health = 1f;
            s.Match.Detonate(0, SalvoItem.Basic, -1, s.Match.Cannons[1].Centre, 1);
            s.Match.Detonate(0, SalvoItem.Basic, -1, s.Match.Cannons[2].Centre, 2);
            s.PlayVolley(new SalvoOrder[3]);
            s.StartRound();
            crew.OpenVolley();
            check("a new round resets every gunner's aim", crew.Members[0].Aim.Power == 50f && crew.Members[0].Aim.Angle == SalvoCrew.StartingAim(s.Match, 0).Angle);
            crew.CloseVolley();
        }

        /// <summary>A whole round played by a scripted "player" who only talks to a rookie gunner (fake translator).</summary>
        private static async Task PlayedSeries(Action<string, bool> check)
        {
            int wins = 0, totalVolleys = 0;
            for (int seed = 1; seed <= 4; seed++)
            {
                float now = 0f;
                var s = new SalvoSeries(new SalvoConfig(), seed, new[]
                {
                    new SalvoPlayer { Name = "You", Personality = SalvoGunnerPersonality.NervousRookie },
                    new SalvoPlayer { Name = "Dummy", Gunner = new Skipper() },
                });
                var crew = new SalvoCrew(s, new FakeSalvoTranslator(), () => now);
                s.StartRound();
                int volleys = 0;
                while (!s.Over && volleys < 60)
                {
                    crew.OpenVolley();
                    now += 2f;
                    await crew.SayAsync(0, Coach(s));
                    now += 10f;
                    s.PlayVolley(crew.CloseVolley());
                    volleys++;
                }
                totalVolleys += volleys;
                if (s.Over && s.WinnerTeam == 0) wins++;
            }
            check($"a scripted player talking only to the gunner wins a round against a sitting target (4/4; {wins}/4, avg {totalVolleys / 4f:0.0} volleys)", wins == 4);
        }

        /// <summary>What a player might say after watching the last shot: short / long by how much, or higher if blocked.</summary>
        private static string Coach(SalvoSeries s)
        {
            IReadOnlyList<SalvoShotReport> shots = s.ShotsOf(0);
            if (shots.Count == 0) return "fire";
            SalvoCannon me = s.Match.Cannons[0], foe = s.Match.Cannons[1];
            SalvoShotReport last = shots[shots.Count - 1];
            float dir = foe.X > me.X ? 1f : -1f;
            float miss = (last.Landing.X - foe.X) * dir;
            if (last.Outcome == SalvoShotOutcome.OffMap) return "a lot less power";
            if (MathF.Abs(miss) < 15f) return "same again";
            // Shells stopping well short near our own cannon mean a hill's in the way.
            if (miss < 0 && MathF.Abs(last.Landing.X - me.X) < MathF.Abs(foe.X - me.X) * 0.4f && last.Order.Power > 60f) return "a lot higher";
            string size = MathF.Abs(miss) > 300f ? "a lot " : MathF.Abs(miss) < 60f ? "a bit " : "";
            return size + (miss < 0 ? "more power" : "less power");
        }
    }
}
