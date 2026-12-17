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

            bool sawClock = false, sawFlying = false, desync = false, lateRefused = false, pickedHeavy = false, clockRanFull = true;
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
                        game.Say(spoke % 2 == 0 ? "a bit more power" : "a little less power", now);
                        spoke++;
                    }
                }
                if (s.Phase == SalvoRoomPhase.Flying && before != SalvoRoomPhase.Flying)
                {
                    sawFlying = true; volleys++;
                    if (game.Series.Match.Cannons[0].Alive && before == SalvoRoomPhase.Clock && now - clockOpenedAt < game.Series.Config.ShotClockSeconds - 0.01f) clockRanFull = false;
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
            check("the clock and flight phases show (the grace only with a slow answer, checked online); while the player's cannon stands, every volley waits the full shot clock (" + game.Series.Config.ShotClockSeconds + " s)", sawClock && sawFlying && clockRanFull);
            check($"orders reach the gunner and its answers land on the radio ({gunner.Calls} calls, {game.Radio.Count(l => l.Text.StartsWith("GUNNER"))} replies)",
                gunner.Calls == spoke && game.RadioReplies == spoke && game.Radio.Any(l => l.Text.StartsWith("GUNNER: \"")) && game.Radio.Any(l => l.Text.StartsWith("YOU: ")));
            check("the weapon picker sets the next shot, and words after the clock are refused", pickedHeavy && lateRefused);
            check($"each volley's words are revealed in the feed ({game.Feed.Count} lines)", game.Feed.Any(l => l.Text.StartsWith("ANN: \"a ")) && game.Feed.Any(l => l.Text.StartsWith("   GUNNER: ")));
        }
    }
}
