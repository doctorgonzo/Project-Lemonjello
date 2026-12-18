using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Salvo;

namespace Coachbots.Dev
{
    /// <summary>
    /// SALVO online (step 4): rooms, the shop, the shot clock and grace, hidden orders, streaming volleys to mirrors, late
    /// joiners and the daily AI budget. The test server runs the fake gunner and short SALVO clocks (SharedFlags).
    /// </summary>
    public static partial class NetChecks
    {
        /// <summary>SALVO timings on test servers: a 2.5 s shot clock, 1.5 s grace, 6 s shop, 0.2 s pause after a volley.</summary>
        private const string SalvoFlags = "--salvo-clock 2.5 --salvo-grace 1.5 --salvo-shop 6 --salvo-pause 0.2";

        /// <summary>`salvo-net`: only the SALVO online checks, on a test server of their own (the full run has them in a server group).</summary>
        public static void RunSalvo(Action<string, bool> check)
        {
            using var oauth = new FakeOAuth();
            using var data = new TempDir();
            ServerProcess server = ServerProcess.Start(oauth, data.Path, out string why);
            check($"server for the SALVO checks starts{(server == null ? ": " + why : "")}", server != null);
            if (server == null) return;
            try
            {
                using var auth = new AuthClient(server.HttpBase);
                SalvoNetChecks(check, server, oauth, auth).GetAwaiter().GetResult();
            }
            catch (Exception e) { check($"SALVO online checks ran without an exception ({e.GetType().Name}: {e.Message})", false); }
            finally { server.Dispose(); }
        }

        private static async Task<SalvoStateInfo> SalvoState(TestClient c, Func<SalvoStateInfo, bool> until = null, double timeoutSeconds = 30)
        {
            var clock = Stopwatch.StartNew();
            while (true)
            {
                double left = timeoutSeconds - clock.Elapsed.TotalSeconds;
                if (left <= 0) throw new TimeoutException("SALVO state never matched");
                SalvoStateInfo s = SalvoCodec.ReadState(Codec.Body(await c.Expect(MsgType.SalvoState, left)));
                if (until == null || until(s)) return s;
            }
        }

        private static async Task<SalvoVolleyInfo> NextVolley(TestClient c, double timeoutSeconds = 30) =>
            SalvoCodec.ReadVolley(Codec.Body(await c.Expect(MsgType.SalvoVolley, timeoutSeconds)));

        private static bool Contains(List<byte[]> msgs, string text)
        {
            byte[] needle = Encoding.UTF8.GetBytes(text);
            return msgs.Any(m => m.AsSpan().IndexOf(needle) >= 0);
        }

        private static async Task SalvoNetChecks(Action<string, bool> check, ServerProcess server, FakeOAuth oauth, AuthClient auth)
        {
            Console.WriteLine("== SALVO online (step 4)");
            string url = server.WsUrl;
            await using var ann = await TestClient.Connect(url, await Dev(auth, "AnnS"));
            await using var ben = await TestClient.Connect(url, await Dev(auth, "BenS"));
            await using var watcher = await TestClient.Connect(url, null);

            // Rules a SALVO room checks.
            ann.Send(Codec.CreateRoom(new RoomConfig { Mode = GameMode.Salvo, Robots = 7 }));
            string tooMany = await ann.Error();
            ann.Send(Codec.CreateRoom(new RoomConfig { Mode = GameMode.Salvo, Robots = 2, Teams = true }));
            string badTeams = await ann.Error();
            ann.Send(Codec.CreateRoom(new RoomConfig { Mode = (GameMode)9, Robots = 2 }));
            string badMode = await ann.Error();
            check($"SALVO rooms take 2 to 6 cannons, teams only with 4 or 6, and an unknown game is refused (\"{tooMany}\" / \"{badTeams}\" / \"{badMode}\")",
                tooMany.Contains("2 to 6") && badTeams.Contains("4 or 6") && badMode.Contains("unknown game"));

            // A 3-cannon SALVO room: Ann and Ben play, the third seat is a computer gunner; someone watches.
            ann.Send(Codec.CreateRoom(new RoomConfig { Mode = GameMode.Salvo, Robots = 3, Speed = 20f, Name = "SALVO TEST" }));
            RoomStateInfo room = await ann.Room();
            ann.Send(Codec.UpdateConfig(new RoomConfig { Mode = GameMode.Arena, Robots = 2 }));
            string switchMode = await ann.Error();
            ben.Send(Codec.ListRooms());
            RoomInfo listed = Codec.ReadRoomList(Codec.Body(await ben.Expect(MsgType.RoomList))).FirstOrDefault(r => r.Id == room.Id);
            check($"a SALVO room is listed as SALVO, 3 cannons, and can't be switched to the arena (\"{switchMode}\")",
                room.Config.Mode == GameMode.Salvo && room.Seats.Length == 3 && listed != null && listed.Mode == GameMode.Salvo && switchMode.Contains("chosen when the room is made"));

            ben.Send(Codec.Watch(room.Id)); await ben.Room();
            watcher.Send(Codec.Watch(room.Id)); await watcher.Room();
            ben.Send(Codec.TakeSeat(1)); await ann.Room(s => s.Seats[1].Taken);
            ann.Send(Codec.PickBot("cocky_ace"));
            RoomStateInfo picked = await ann.Room(s => s.Seats[0].Bot == "cocky_ace");
            ben.Send(Codec.PickBot("Sniper"));
            string badGunner = await ben.Error();
            check($"players pick their gunner before the series; the seat shows it (\"{picked.Seats[0].BotName}\") and an unknown one is refused (\"{badGunner}\")",
                picked.Seats[0].BotName == "Cocky ace" && badGunner.Contains("unknown gunner"));

            ann.Send(Codec.Order("more power"));
            string tooEarly = await ann.Error();
            ann.Send(Codec.SetReady(true)); ben.Send(Codec.SetReady(true));
            await ann.Room(s => s.Seats[0].Ready && s.Seats[1].Ready);
            ann.Send(Codec.StartMatch());

            // The shop.
            SalvoStateInfo shop = await SalvoState(ann, s => s.Phase == SalvoRoomPhase.Shop);
            SalvoStateInfo watchShop = await SalvoState(watcher, s => s.Phase == SalvoRoomPhase.Shop);
            check($"orders before a round are refused (\"{tooEarly}\"); START opens the shop for everyone, Ann sees she is cannon 0 with {shop.Players[0].Money} money, the watcher is nobody",
                tooEarly.Contains("during a round") && shop.Me == 0 && shop.Players.Length == 3 && shop.Players[0].Money == 1000 && shop.Players[0].Gunner == "cocky_ace"
                && !shop.Players[0].Computer && shop.Players[2].Computer && watchShop.Me == -1);
            ann.Send(SalvoCodec.Buy(SalvoItem.Heavy));
            SalvoStateInfo bought = await SalvoState(ann, s => s.Players[0].Items[(int)SalvoItem.Heavy] == 1);
            ann.Send(SalvoCodec.Buy(SalvoItem.Nuke));
            string broke = await ann.Error();
            ben.Send(SalvoCodec.Buy(SalvoItem.Basic));
            string notForSale = await ben.Error();
            check($"in the shop Ann buys a heavy shell (money {bought.Players[0].Money}); a nuke she can't afford and the free basic shell are refused (\"{broke}\" / \"{notForSale}\")",
                bought.Players[0].Money == 400 && broke.Contains("not enough") && notForSale.Contains("not for sale"));

            var shopClock = Stopwatch.StartNew();
            ann.Send(Codec.SetReady(true)); ben.Send(Codec.SetReady(true));
            SalvoRoundStartInfo annRound = SalvoCodec.ReadRound(Codec.Body(await ann.Expect(MsgType.SalvoRound)));
            double shopTook = shopClock.Elapsed.TotalSeconds;
            SalvoRoundStartInfo watchRound = SalvoCodec.ReadRound(Codec.Body(await watcher.Expect(MsgType.SalvoRound)));
            check($"once both players are READY the shop closes early ({shopTook:0.0} s of 6) and everyone gets the round: map seed and setups, the heavy shell on Ann's cannon",
                shopTook < 4 && annRound.Seed == watchRound.Seed && annRound.Round == 1 && annRound.Setups.Length == 3 && annRound.Setups[0].Items[(int)SalvoItem.Heavy] == 1);

            var watchMirror = new SalvoMirror(watchRound);
            var annMirror = new SalvoMirror(annRound);

            // Volley 1: Ann speaks and picks her heavy shell; Ben stays silent.
            SalvoStateInfo clock1 = await SalvoState(ann, s => s.Phase == SalvoRoomPhase.Clock);
            check($"the shot clock runs ({clock1.SecondsLeft:0.0} s left); Ann's gunner starts at 45 degrees toward the nearest enemy, 50% power",
                clock1.SecondsLeft > 1.5f && clock1.SecondsLeft <= 2.5f && (clock1.MyAngle == 45f || clock1.MyAngle == 135f) && clock1.MyPower == 50f);
            ann.Send(SalvoCodec.PickItem(SalvoItem.Heavy));
            SalvoStateInfo pickedHeavy = await SalvoState(ann, s => s.MyItem == SalvoItem.Heavy);
            ann.Send(Codec.Order("a lot more power zebra"));
            SalvoRadioInfo radio = SalvoCodec.ReadRadio(Codec.Body(await ann.Expect(MsgType.SalvoRadio)));
            SalvoStateInfo benSees = await SalvoState(ben, s => s.Players[0].Ordered);
            ben.Send(SalvoCodec.PickItem(SalvoItem.Nuke));
            string noNuke = await ben.Error();
            watcher.Send(Codec.Order("fire"));
            string watcherOrder = await watcher.Error();
            check($"Ann's gunner radios back to her alone (\"{radio.Reply}\", power {radio.Power:0}%), {radio.OrdersLeft} gunner orders left this hour",
                radio.Ok && radio.Words == "a lot more power zebra" && radio.Power > 50f && radio.Reply.Length > 0 && radio.OrdersLeft > 0 && pickedHeavy.Me == 0);
            check($"Ben sees that Ann has spoken but not her aim or weapon; he can't pick a nuke he doesn't have, and a watcher can't order (\"{noNuke}\" / \"{watcherOrder}\")",
                benSees.Me == 1 && benSees.MyItem == SalvoItem.Basic && benSees.MyPower == 50f && noNuke.Contains("none of those") && watcherOrder.Contains("sign in"));

            List<byte[]> benBefore = await ben.Collect(0.1);
            SalvoVolleyInfo v1 = await NextVolley(ann);
            List<byte[]> benUntil = benBefore.Concat(await ben.Collect(0.05)).ToList();
            SalvoVolleyInfo watchV1 = await NextVolley(watcher);
            check($"the volley fires with every order revealed: Ann's heavy shell at {v1.Orders[0].Power:0}%, Ben silent, the computer's own shot (outcomes {string.Join("/", v1.Outcomes)})",
                v1.Turn == 1 && v1.Outcomes[0] == (byte)SalvoDeskOutcome.Fired && v1.Orders[0].Fire && v1.Orders[0].Item == SalvoItem.Heavy && v1.Words[0] == "a lot more power zebra"
                && v1.Outcomes[1] == (byte)SalvoDeskOutcome.Silent && !v1.Orders[1].Fire && v1.Outcomes[2] == SalvoOutcomes.Computer && v1.Orders[2].Fire);
            List<byte[]> benUpToVolley = new List<byte[]>();
            foreach (byte[] m in benUntil) { if (Codec.TypeOf(m) == MsgType.SalvoVolley) break; benUpToVolley.Add(m); }
            check("Ann's words never reached Ben before the volley fired", !Contains(benUpToVolley, "zebra"));

            watchMirror.Push(watchV1);
            int ticks = 0;
            while (watchMirror.Advance()) ticks++;
            check($"the watcher's mirror replays the volley tick by tick ({ticks} ticks, the server said {v1.Ticks}) and ends on the server's state hash",
                !watchMirror.Desynced && watchMirror.VolleysPlayed == 1 && ticks == v1.Ticks);

            // Volley 2: a slow translation misses the grace; words after the buzzer are dropped.
            await SalvoState(ann, s => s.Phase == SalvoRoomPhase.Clock && s.Turn == 2);
            var volleyClock = Stopwatch.StartNew();
            ann.Send(Codec.Order("delay=6 more power"));
            await Task.Delay(2700);
            ann.Send(Codec.Order("higher"));
            string afterBuzzer = await ann.Error();
            SalvoVolleyInfo v2 = await NextVolley(ann);
            double fired = volleyClock.Elapsed.TotalSeconds;
            check($"a translation that misses the 1.5 s grace skips the shot (outcome {v2.Outcomes[0]}; fired after {fired:0.0} s, not waiting the 6 s answer), and words after the buzzer are refused (\"{afterBuzzer}\")",
                v2.Turn == 2 && v2.Outcomes[0] == (byte)SalvoDeskOutcome.Late && !v2.Orders[0].Fire && fired < 4.6 && afterBuzzer.Contains("ran out"));

            // A late watcher catches up from the round's start.
            await using var late = await TestClient.Connect(url, null);
            late.Send(Codec.Watch(room.Id));
            SalvoRoundStartInfo lateRound = SalvoCodec.ReadRound(Codec.Body(await late.Expect(MsgType.SalvoRound)));
            var lateMirror = new SalvoMirror(lateRound);
            lateMirror.Push(await NextVolley(late, 5));
            lateMirror.Push(await NextVolley(late, 5));
            lateMirror.CatchUp();
            annMirror.Push(v1); annMirror.Push(v2); annMirror.CatchUp();
            check($"someone joining mid-round gets the round and its volleys so far; their mirror catches up to the server's state ({lateMirror.VolleysPlayed} volleys)",
                lateRound.Seed == annRound.Seed && lateMirror.VolleysPlayed == 2 && !lateMirror.Desynced && !annMirror.Desynced
                && lateMirror.Match.StateHash() == annMirror.Match.StateHash());

            // Volley 3: both players' orders in: it fires without waiting out the clock. Then Ann asks for the round again.
            await SalvoState(ann, s => s.Phase == SalvoRoomPhase.Clock && s.Turn == 3);
            var early = Stopwatch.StartNew();
            ann.Send(SalvoCodec.Hold(true));
            ann.Send(Codec.Order("more power"));
            ben.Send(Codec.Order("more power"));
            SalvoStateInfo newAim = await SalvoState(ben, s => s.Turn == 3 && s.MyPower != 50f);
            await Task.Delay(700);
            bool held = !(await ann.Collect(0.05)).Any(m => Codec.TypeOf(m) == MsgType.SalvoVolley);
            ann.Send(SalvoCodec.Hold(false));
            SalvoVolleyInfo v3 = await NextVolley(ann);
            double took = early.Elapsed.TotalSeconds;
            check($"with both orders in the volley fires early ({took:0.0} s of 2.5), but not while Ann is still typing; Ben's panel shows his gunner's new aim ({newAim.MyPower:0}%) before it fires",
                held && v3.Turn == 3 && took < 2.3 && v3.Orders[0].Fire && v3.Orders[1].Fire && v3.Orders[1].Power == newAim.MyPower);
            ann.Send(SalvoCodec.Skip());
            string noSkip = await ann.Error();
            ann.Send(SalvoCodec.Resync());
            SalvoRoundStartInfo reRound = SalvoCodec.ReadRound(Codec.Body(await ann.Expect(MsgType.SalvoRound)));
            var reMirror = new SalvoMirror(reRound);
            for (int i = 0; i < 3; i++) reMirror.Push(await NextVolley(ann, 5));
            reMirror.CatchUp();
            annMirror.Push(v3); annMirror.CatchUp();
            check($"asking for a resync brings the round and its volleys again ({reMirror.VolleysPlayed}), in step; skipping is refused while players stand (\"{noSkip}\")",
                reRound.Seed == annRound.Seed && reMirror.VolleysPlayed == 3 && !reMirror.Desynced && reMirror.Match.StateHash() == annMirror.Match.StateHash() && noSkip.Contains("still in it"));

            // The players leave: the computer plays the series out alone, without the clock, and the watchers see it end.
            await ann.DisposeAsync();
            await ben.DisposeAsync();
            var played = new List<SalvoVolleyInfo>();
            var rounds = new List<SalvoRoundStartInfo> { watchRound };
            SalvoMirror mirror = watchMirror;
            bool desync = false;
            RoomStateInfo end = null;
            var until = Stopwatch.StartNew();
            while (end == null && until.Elapsed.TotalSeconds < 90)
            {
                byte[] msg = await watcher.Next(10);
                if (msg == null) break;
                switch (Codec.TypeOf(msg))
                {
                    case MsgType.SalvoVolley:
                        SalvoVolleyInfo v = SalvoCodec.ReadVolley(Codec.Body(msg));
                        played.Add(v); mirror.Push(v); mirror.CatchUp(); desync |= mirror.Desynced;
                        break;
                    case MsgType.SalvoRound:
                        SalvoRoundStartInfo r = SalvoCodec.ReadRound(Codec.Body(msg));
                        rounds.Add(r); mirror = new SalvoMirror(r);
                        break;
                    case MsgType.RoomState:
                        RoomStateInfo rs = Codec.ReadRoomState(Codec.Body(msg));
                        if (rs.State == 0) end = rs;
                        break;
                }
            }
            SalvoStateInfo over = end == null ? null : await SalvoState(watcher, s => s.Phase == SalvoRoomPhase.Over, 5);
            check($"with no players left the computer plays the series out ({played.Count} more volleys), the watcher's mirror never desyncs, and the room ends on \"{end?.LastReason}\"",
                end != null && over != null && !desync && played.Count > 0 && (end.LastReason == "won the series" || end.LastReason == "drawn series") && over.RoundWinners.Length == 1);

            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
            {
                JsonElement status = await AdminStatus(http, server);
                (int calls, decimal dollars) = Kind(status, "gunner");
                check($"gunner calls count against the daily AI budget as their own kind (all of Ann's and Ben's, the late one too: {calls} calls, ${dollars:0.0000})", calls == 4 && dollars > 0m);
            }

            // The daily AI budget: a server with no budget refuses gunner orders before calling anything.
            using var data = new TempDir();
            ServerProcess broke0 = ServerProcess.Start(oauth, data.Path, out string why, "--dev-auth --fake-orders --daily-cap 0 " + SalvoFlags.Replace("--salvo-shop 6", "--salvo-shop 0.5"));
            check($"a server with no AI budget starts{(broke0 == null ? ": " + why : "")}", broke0 != null);
            if (broke0 == null) return;
            try
            {
                using var auth0 = new AuthClient(broke0.HttpBase);
                await using var cid = await TestClient.Connect(broke0.WsUrl, await Dev(auth0, "CidS"));
                cid.Send(Codec.CreateRoom(new RoomConfig { Mode = GameMode.Salvo, Robots = 2, Speed = 20f }));
                await cid.Room();
                cid.Send(Codec.SetReady(true)); await cid.Room(s => s.Seats[0].Ready);
                cid.Send(Codec.StartMatch());
                await SalvoState(cid, s => s.Phase == SalvoRoomPhase.Clock);
                cid.Send(Codec.Order("more power"));
                string usedUp = await cid.Error();
                check($"with the day's AI budget used up, gunner orders are refused (\"{usedUp}\")", usedUp.Contains("budget"));
            }
            finally { broke0.Dispose(); }
        }

        private sealed class TempDir : IDisposable
        {
            public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "coachbots-test-" + Guid.NewGuid().ToString("N"));
            public void Dispose() { try { Directory.Delete(Path, true); } catch { } }
        }
    }
}
