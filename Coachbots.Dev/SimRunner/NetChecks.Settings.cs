using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Coachbots.Net;
using Coachbots.Salvo;
using Coachbots.Settings;

namespace Coachbots.Dev
{
    public static partial class NetChecks
    {
        /// <summary>Game settings online: run from the SALVO online group.</summary>
        public static void RunSettings(Action<string, bool> check)
        {
            Console.WriteLine("== Game settings on a server (settings files)");
            using var oauth = new FakeOAuth();
            try { SettingsOnline(check, oauth).GetAwaiter().GetResult(); }
            catch (Exception e) { check($"the settings server checks ran without an exception ({e.GetType().Name}: {e.Message})", false); }
        }

        /// <summary>A test server with its own salvo.json: it plays by it, tells players at Welcome, and replays need it.</summary>
        private static async Task SettingsOnline(Action<string, bool> check, FakeOAuth oauth)
        {
            using var data = new TempDir();
            string dir = Path.Combine(data.Path, "settings");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "salvo.json"), "// a friend's server\n{\n  \"Gravity\": 220,\n  \"StartingMoney\": 1234,\n  \"NoSuchSetting\": 1,\n}\n");
            ServerProcess server = ServerProcess.Start(oauth, data.Path, out string why);
            check($"a server with its own settings file starts{(server == null ? ": " + why : "")}", server != null);
            if (server == null) return;
            try
            {
                using var auth = new AuthClient(server.HttpBase);
                await using var ann = await TestClient.Connect(server.WsUrl, await Dev(auth, "SetAnn"));
                string arenaFile = Path.Combine(dir, "arena.json");
                string log = Directory.Exists(Path.Combine(data.Path, "logs")) ? string.Join("\n", Directory.GetFiles(Path.Combine(data.Path, "logs")).Select(f => { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); using var r = new StreamReader(s); return r.ReadToEnd(); })) : "";
                check("the server reads salvo.json, writes a full arena.json where there was none, and logs the unknown setting",
                    File.Exists(arenaFile) && File.ReadAllText(arenaFile).Contains("\"TopSpeed\"") && log.Contains("NoSuchSetting") && log.Contains("2 changed from the defaults"));
                check("players get the server's settings at Welcome (protocol 9: arena, SALVO and Punch!)",
                    ann.Welcome.Protocol == Codec.ProtocolVersion && ann.Welcome.PunchSettings.Contains("\"RoundSeconds\"") && ann.Welcome.SalvoSettings.Contains("\"Gravity\": 220,") && ann.Welcome.SalvoSettings.Contains("\"StartingMoney\": 1234") && ann.Welcome.ArenaSettings.Contains("\"TopSpeed\""));

                ann.Send(Codec.CreateRoom(new RoomConfig { Mode = GameMode.Salvo, Robots = 2, Name = "SETTINGS" }));
                await ann.Room();
                ann.Send(Codec.SetReady(true));
                await ann.Room(s => s.Seats[0].Ready);
                ann.Send(Codec.StartMatch());
                SalvoStateInfo shop = SalvoCodec.ReadState(Codec.Body(await ann.Expect(MsgType.SalvoState, 30)));
                while (shop.Phase != SalvoRoomPhase.Shop) shop = SalvoCodec.ReadState(Codec.Body(await ann.Expect(MsgType.SalvoState, 30)));
                check($"the series runs on the file's numbers (starting money {shop.Players[0].Money})", shop.Players[0].Money == 1234);
                SalvoRoundStartInfo round = SalvoCodec.ReadRound(Codec.Body(await ann.Expect(MsgType.SalvoRound, 30)));
                SalvoVolleyInfo volley = SalvoCodec.ReadVolley(Codec.Body(await ann.Expect(MsgType.SalvoVolley, 30)));

                GameSettings.Salvo.UseRemote(ann.Welcome.SalvoSettings, typeof(SalvoConfig)); // what the game's NetClient does at Welcome
                var withServers = new SalvoMirror(round);
                withServers.Push(volley); withServers.CatchUp();
                GameSettings.Salvo.ClearRemote();
                var withOwn = new SalvoMirror(round);
                withOwn.Push(volley); withOwn.CatchUp();
                check($"a replay with the server's settings matches the server's state hash; one with this machine's own settings doesn't (gravity {withServers.Match.Config.Gravity} vs {withOwn.Match.Config.Gravity})",
                    !withServers.Desynced && withServers.VolleysPlayed == 1 && withOwn.Desynced);
            }
            finally
            {
                GameSettings.Salvo.ClearRemote();
                server.Dispose();
            }
        }
    }
}
