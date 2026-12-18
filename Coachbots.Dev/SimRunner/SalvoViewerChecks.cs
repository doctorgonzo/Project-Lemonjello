using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Salvo;
using Coachbots.SalvoViewer;

namespace Coachbots.Dev
{
    /// <summary>
    /// Step 5: the SALVO screens' local game, driven the way the viewer drives it (Update each frame, the mirror replayed
    /// at 60 ticks a second), with a pretend clock and the keyword gunner answering at once.
    /// </summary>
    public static class SalvoViewerChecks
    {
        /// <summary>The keyword gunner, answering synchronously (no thread hops in a console run).</summary>
        private sealed class InstantGunner : ISalvoTranslator
        {
            public int Calls;
            public Task<SalvoTranslation> TranslateAsync(SalvoTranslationRequest req, CancellationToken ct = default)
            {
                Calls++;
                return Task.FromResult(FakeSalvoTranslator.Translate(req));
            }
        }

        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== SALVO viewer: the local game (step 5)");
            float now = 0f;
            var gunner = new InstantGunner();
            var game = new SalvoLocalGame("ANN", SalvoGunnerPersonality.OldVeteran, 3, 3, false, gunner, () => now, 7);
            check("a local game opens on the shop with the player as cannon 0 and two computer gunners",
                game.State.Phase == SalvoRoomPhase.Shop && game.State.Me == 0 && game.State.Players.Length == 3 && !game.State.Players[0].Computer
                && game.State.Players[1].Computer && game.State.Players[0].Money == 1000);
            game.Buy(SalvoItem.Heavy);
            game.Buy(SalvoItem.Nuke);
            check($"buying in the shop takes money and refuses what you can't afford (money {game.State.Players[0].Money}, \"{game.Note}\")",
                game.State.Players[0].Money == 400 && game.State.Players[0].Items[(int)SalvoItem.Heavy] == 1 && game.Note.Contains("NOT ENOUGH"));

            bool sawClock = false, sawFlying = false, desync = false, lateRefused = false, pickedHeavy = false, aimShown = true;
            float slowest = 0f;
            int volleys = 0, rounds = 0, spoke = 0;
            SalvoMirror lastMirror = null;
            float clockOpenedAt = -1f;
            int frames = 0;
            while (game.State.Phase != SalvoRoomPhase.Over && frames++ < 400000)
            {
                SalvoRoomPhase before = game.State.Phase;
                if (before == SalvoRoomPhase.Shop) game.SetReady(true);
                game.Update(now);
                SalvoStateInfo s = game.State;
                if (game.Mirror != lastMirror) { lastMirror = game.Mirror; rounds++; }
                if (s.Phase == SalvoRoomPhase.Clock)
                {
                    if (before != SalvoRoomPhase.Clock) { clockOpenedAt = now; sawClock = true; }
                    // Speak once per volley, two seconds in; pick the heavy shell on the first volley.
                    if (game.CanSpeak && now - clockOpenedAt >= 2f && now - clockOpenedAt < 2.02f)
                    {
                        if (!pickedHeavy && s.Players[0].Items[(int)SalvoItem.Heavy] > 0) { game.PickItem(SalvoItem.Heavy); pickedHeavy = game.State.MyItem == SalvoItem.Heavy; }
                        bool up = spoke % 2 == 0;
                        float power = s.MyPower;
                        game.Say(up ? "a bit more power" : "a little less power", now);
                        spoke++;
                        game.Update(now);
                        aimShown &= up ? game.State.MyPower > power : game.State.MyPower < power;
                    }
                }
                if (s.Phase == SalvoRoomPhase.Flying && before != SalvoRoomPhase.Flying)
                {
                    sawFlying = true; volleys++;
                    if (game.Series.Match.Cannons[0].Alive && before == SalvoRoomPhase.Clock) slowest = MathF.Max(slowest, now - clockOpenedAt);
                    if (volleys == 2) { game.Say("too late", now); lateRefused = game.Note.Contains("RAN OUT"); }
                }
                // The viewer replays at 60 ticks a second: one tick per 1/60 s frame.
                game.Mirror?.Advance();
                if (game.Mirror != null) desync |= game.Mirror.Desynced;
                now += 1f / 60f;
            }
            check($"the series plays to the end through the screens' messages ({rounds} rounds, {volleys} volleys, {spoke} orders; winner {game.State.Winner})",
                game.State.Phase == SalvoRoomPhase.Over && rounds >= 2 && volleys > 5 && game.State.RoundWinners.Length == rounds);
            check("the replay mirror matches the game's state hash after every volley", !desync);
            check("the clock and flight phases show (the grace only with a slow answer, checked online); with the player's order in, the volley doesn't wait out the " + game.Series.Config.ShotClockSeconds + " s clock (slowest " + slowest.ToString("0.0") + " s)", sawClock && sawFlying && slowest < 2f + game.Series.Config.OrdersInSeconds + 0.2f);
            check("the aim on screen is the one the gunner just set, before the volley fires", aimShown && spoke > 0);
            check($"orders reach the gunner and its answers land on the radio ({gunner.Calls} calls, {game.Radio.Count(l => l.Text.StartsWith("GUNNER"))} replies)",
                gunner.Calls == spoke && game.RadioReplies == spoke && game.Radio.Any(l => l.Text.StartsWith("GUNNER (")) && game.Radio.Any(l => l.Text.StartsWith("YOU: ")));
            check("the weapon picker sets the next shot, and words after the clock are refused", pickedHeavy && lateRefused);
            check($"each volley's words are revealed in the feed ({game.Feed.Count} lines)", game.Feed.Any(l => l.Text.StartsWith("ANN: \"a ")) && game.Feed.Any(l => l.Text.StartsWith("   GUNNER: ")));
            SalvoPlayer me = game.Series.Players[0];
            check($"the panel carries the round's pay and the series totals (shots {game.State.Players[0].Shots}, hits {game.State.Players[0].Hits}, damage {game.State.Players[0].Damage})",
                game.State.Players[0].Shots == me.Shots && me.Shots > 0 && me.Hits <= me.Shots && game.State.RoundLimits.Length == rounds
                && game.State.Players.All(p => p.PaidSurvival == 0 || p.PaidSurvival == game.Series.Config.MoneySurvival));

            // Items without a word, and skipping to the result once the player is out.
            now = 0f;
            var g2 = new InstantGunner();
            var quiet = new SalvoLocalGame("BEA", SalvoGunnerPersonality.OldVeteran, 6, 1, false, g2, () => now, 11);
            check("six cannons, six different names", quiet.State.Players.Select(p => p.Name).Distinct().Count() == 6);
            quiet.Buy(SalvoItem.RepairKit);
            quiet.SetReady(true);
            quiet.Update(now); quiet.Update(now);
            quiet.PickItem(SalvoItem.RepairKit);
            float picked = now;
            while (quiet.State.Phase != SalvoRoomPhase.Flying && now < 20f) { now += 0.1f; quiet.Update(now); }
            check($"a repair kit picked without a word is the order: no AI call, and no waiting for the clock ({now - picked:0.0} s)",
                g2.Calls == 0 && now - picked < 3f && quiet.Series.Match.Events.Any(e => e.Type == SalvoEventType.Repaired && e.Cannon == 0) && quiet.Feed.Any(l => l.Text.Contains("USED A REPAIR KIT")));
            check("nobody skips while the player's cannon stands", !quiet.CanSkip);
            quiet.Series.Match.Cannons[0].Health = 1f;
            quiet.Series.Match.Detonate(1, SalvoItem.Basic, -1, quiet.Series.Match.Cannons[0].Centre, 0);
            quiet.Mirror.CatchUp();
            quiet.Mirror.Match.Cannons[0].Health = 1f;
            quiet.Mirror.Match.Detonate(1, SalvoItem.Basic, -1, quiet.Mirror.Match.Cannons[0].Centre, 0);
            quiet.Update(now);
            bool could = quiet.CanSkip;
            quiet.Skip();
            quiet.Update(now);
            check($"out of the round, SKIP plays the computers' volleys at once ({quiet.Series.Match.Turn} volleys) and leaves the last one to watch",
                could && quiet.Series.Match.RoundOver && quiet.Mirror.Queued == 1 && quiet.JumpedTo > 0 && quiet.JumpedTo == quiet.Mirror.Match.Events.Count);
            quiet.Mirror.CatchUp();
            check("...in step with the game", !quiet.Mirror.Desynced && quiet.Mirror.Match.RoundOver);
        }
    }
}
