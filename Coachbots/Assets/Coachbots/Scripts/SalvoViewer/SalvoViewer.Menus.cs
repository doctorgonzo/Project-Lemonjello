using System;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Salvo;
using Coachbots.Viewer;
using UnityEngine;

namespace Coachbots.SalvoViewer
{
    /// <summary>SALVO's menus: title, local setup, the online room list and a room's seats.</summary>
    public sealed partial class SalvoViewer
    {
        private static readonly int[] BestOfChoices = { 1, 3, 5, 7 };
        private SalvoMatch _backdrop;

        /// <summary>A still battlefield behind the menus.</summary>
        private void DrawBackdrop()
        {
            if (_backdrop == null)
            {
                var setups = new[] { new SalvoCannonSetup { Name = "A" }, new SalvoCannonSetup { Name = "B" }, new SalvoCannonSetup { Name = "C" } };
                _backdrop = new SalvoMatch(new SalvoConfig(), 20261217, setups);
            }
            DrawLand(_world, _backdrop, 20261217);
            for (int i = 0; i < _backdrop.Cannons.Count; i++)
                DrawCannon(_world, _backdrop.Cannons[i], i, i == 0 ? 50f : i == 1 ? 130f : 115f, false);
        }

        private void DrawTitle()
        {
            Vector2 c = new Vector2(MapW * 0.5f, 560f);
            PanelBox(new Rect(c.x - 420f, c.y - 300f, 840f, 520f));
            _ui.Text("SALVO", c + new Vector2(0f, 120f), 96f, SalvoColors.Accent, TextAlign.Center, 0f);
            _ui.Text("CALL EVERY SHOT IN WORDS  ·  YOUR GUNNER AIMS", c + new Vector2(0f, 70f), 20f, SalvoColors.InkDim, TextAlign.Center, 0f);
            Button(new Rect(c.x - 220f, c.y - 30f, 440f, 70f), "PLAY LOCAL", SalvoColors.Cannons[0], true, () => _screen = Screen.LocalSetup, 26f);
            Button(new Rect(c.x - 220f, c.y - 120f, 440f, 70f), "PLAY ONLINE", SalvoColors.Cannons[1], true, StartOnline, 26f);
            Button(new Rect(c.x - 220f, c.y - 210f, 440f, 70f), "BACK TO THE ARENA", SalvoColors.InkDim, true, () => SalvoLaunch.BackToArena(), 22f);
            _ui.Text("ESC BACK TO THE ARENA", c + new Vector2(0f, -275f), 16f, SalvoColors.InkDim, TextAlign.Center, 0f);
        }

        private static int Next(int[] options, int value, int step)
        {
            int i = Array.IndexOf(options, value);
            return options[((i < 0 ? 0 : i) + step + options.Length) % options.Length];
        }

        private void DrawLocalSetup()
        {
            Vector2 c = new Vector2(MapW * 0.5f, 520f);
            PanelBox(new Rect(c.x - 560f, c.y - 330f, 1120f, 700f));
            _ui.Text("SALVO  ·  AGAINST THE COMPUTER", c + new Vector2(0f, 310f), 34f, SalvoColors.Accent, TextAlign.Center, 0f);
            float x = c.x - 180f, y = c.y + 220f;
            Stepper(x, y, "CANNONS", _setupCannons.ToString(), () => _setupCannons = Math.Max(2, _setupCannons - 1), () => _setupCannons = Math.Min(MatchSetup.SalvoMaxSeats, _setupCannons + 1));
            bool teamsOk = _setupCannons == 4 || _setupCannons == 6;
            Stepper(x, y - 70f, "TEAMS", teamsOk && _setupTeams ? "TWO SIDES" : "EVERY CANNON FOR ITSELF", () => _setupTeams = !_setupTeams, () => _setupTeams = !_setupTeams, teamsOk);
            Stepper(x, y - 140f, "ROUNDS", _setupBestOf == 1 ? "ONE ROUND" : "BEST OF " + _setupBestOf,
                () => _setupBestOf = Next(BestOfChoices, _setupBestOf, -1), () => _setupBestOf = Next(BestOfChoices, _setupBestOf, 1));
            SalvoGunnerPersonality g = SalvoGunners.All[_setupGunner];
            Stepper(x, y - 210f, "YOUR GUNNER", SalvoGunners.Title(g).ToUpperInvariant(),
                () => _setupGunner = (_setupGunner + SalvoGunners.All.Length - 1) % SalvoGunners.All.Length, () => _setupGunner = (_setupGunner + 1) % SalvoGunners.All.Length);
            DrawBlurb(SalvoGunners.Blurb(g), new Vector2(c.x, y - 270f), 900f);
            _ui.Text("THE OTHER CANNONS ARE COMPUTER GUNNERS", new Vector2(c.x, c.y - 170f), 18f, SalvoColors.InkDim, TextAlign.Center, 0f);
            Button(new Rect(c.x - 200f, c.y - 290f, 400f, 70f), "START", SalvoColors.Good, true, StartLocal, 28f);
            Button(new Rect(c.x - 540f, c.y - 290f, 200f, 70f), "BACK", SalvoColors.InkDim, true, () => _screen = Screen.Title, 20f);
        }

        /// <summary>Wraps a blurb into lines under a width.</summary>
        private void DrawBlurb(string text, Vector2 top, float width, float size = 18f)
        {
            string[] words = (text ?? "").ToUpperInvariant().Split(' ');
            string line = "";
            float y = top.y;
            foreach (string w in words)
            {
                string tryLine = line.Length == 0 ? w : line + " " + w;
                if (SdfFont.Measure(tryLine, size) > width && line.Length > 0)
                {
                    _ui.Text(line, new Vector2(top.x, y), size, SalvoColors.InkDim, TextAlign.Center, 0f);
                    y -= size * 1.6f; line = w;
                }
                else line = tryLine;
            }
            if (line.Length > 0) _ui.Text(line, new Vector2(top.x, y), size, SalvoColors.InkDim, TextAlign.Center, 0f);
        }

        // ------------------------------------------------------------ online

        private int _roomCannons = 3, _roomBestOf = 1;
        private bool _roomTeams;

        private void DrawLobby()
        {
            var on = (SalvoOnlineGame)_game;
            Vector2 c = new Vector2(MapW * 0.5f, 520f);
            PanelBox(new Rect(c.x - 700f, c.y - 340f, 1400f, 720f));
            _ui.Text("SALVO ONLINE", c + new Vector2(0f, 320f), 34f, SalvoColors.Accent, TextAlign.Center, 0f);
            string status = on.Failure != null && on.Welcomed ? "DISCONNECTED: " + on.Failure.ToUpperInvariant()
                : !on.Welcomed ? (on.Failure != null ? $"NO SERVER ANSWERED AT {on.Server.ToUpperInvariant()}  ·  IS IT RUNNING?" : "CONNECTING TO " + on.Server.ToUpperInvariant() + "...")
                : on.SignedIn ? $"SIGNED IN AS {on.MyName.ToUpperInvariant()}  ·  {on.Server.ToUpperInvariant()}"
                : "WATCHING ONLY  ·  SIGN IN THROUGH THE ARENA'S PLAY ONLINE TO PLAY";
            // Kept narrower than the gap to the RETRY button (centred, so 880 wide reaches 440 either side).
            _ui.Text(Fit(status, 16f, 880f), c + new Vector2(0f, 285f), 16f, on.Failure != null ? SalvoColors.Warn : SalvoColors.InkDim, TextAlign.Center, 0f);
            if (on.Failure != null) Button(new Rect(c.x + 460f, c.y + 268f, 200f, 44f), "RETRY", SalvoColors.Accent, true, on.Reconnect, 18f);

            // Rooms
            float lx = c.x - 660f, y = c.y + 220f;
            _ui.Text("ROOMS", new Vector2(lx, y), 20f, SalvoColors.Ink, TextAlign.Left, 0f);
            y -= 50f;
            if (on.Rooms.Count == 0) _ui.Text(on.Welcomed ? "NO SALVO ROOMS YET" : "", new Vector2(lx, y), 18f, SalvoColors.InkDim, TextAlign.Left, 0f);
            int shown = 0;
            foreach (RoomInfo r in on.Rooms)
            {
                if (shown++ >= 7) break;
                string line = $"{r.Name}  ·  {r.Humans}/{r.Robots} PLAYERS{(r.Teams ? "  ·  TEAMS" : "")}  ·  {(r.State == 1 ? "PLAYING" : "WAITING")}";
                _ui.Text(line.ToUpperInvariant(), new Vector2(lx, y), 18f, SalvoColors.Ink, TextAlign.Left, 0f);
                string id = r.Id;
                Button(new Rect(lx + 700f, y - 12f, 160f, 42f), r.State == 1 ? "WATCH" : "JOIN", SalvoColors.Cannons[0], true, () => on.Join(id), 18f);
                y -= 58f;
            }

            // New room
            float rx = c.x + 260f, ry = c.y + 220f;
            _ui.Text("NEW ROOM", new Vector2(rx + 150f, ry), 20f, SalvoColors.Ink, TextAlign.Center, 0f);
            bool can = on.SignedIn && on.Failure == null;
            MiniStepper(rx, ry - 60f, "CANNONS", _roomCannons.ToString(), () => _roomCannons = Math.Max(2, _roomCannons - 1), () => _roomCannons = Math.Min(MatchSetup.SalvoMaxSeats, _roomCannons + 1), can);
            bool teamsOk = _roomCannons == 4 || _roomCannons == 6;
            MiniStepper(rx, ry - 120f, "TEAMS", teamsOk && _roomTeams ? "YES" : "NO", () => _roomTeams = !_roomTeams, () => _roomTeams = !_roomTeams, can && teamsOk);
            MiniStepper(rx, ry - 180f, "ROUNDS", _roomBestOf == 1 ? "1" : "BEST OF " + _roomBestOf, () => _roomBestOf = Next(BestOfChoices, _roomBestOf, -1), () => _roomBestOf = Next(BestOfChoices, _roomBestOf, 1), can);
            Button(new Rect(rx, ry - 270f, 300f, 60f), "CREATE ROOM", SalvoColors.Good, can, () => on.CreateRoom(_roomCannons, _roomBestOf, _roomTeams && teamsOk), 20f);
            Button(new Rect(c.x - 660f, c.y - 320f, 200f, 56f), "BACK", SalvoColors.InkDim, true, () => { EndGame(); _screen = Screen.Title; }, 18f);
        }


        /// <summary>The text cut short with "..." so it is no wider than maxWidth at this size.</summary>
        private static string Fit(string text, float size, float maxWidth)
        {
            if (SdfFont.Measure(text, size) <= maxWidth) return text;
            int n = text.Length;
            while (n > 1 && SdfFont.Measure(text.Substring(0, n) + "...", size) > maxWidth) n--;
            return text.Substring(0, n).TrimEnd() + "...";
        }
        private void MiniStepper(float x, float y, string label, string value, Action less, Action more, bool enabled)
        {
            _ui.Text(label, new Vector2(x, y), 16f, SalvoColors.InkDim, TextAlign.Left, 0f);
            Button(new Rect(x + 130f, y - 10f, 40f, 38f), "<", SalvoColors.Accent, enabled, less, 16f);
            _ui.Text(value, new Vector2(x + 230f, y), 18f, enabled ? SalvoColors.Ink : SalvoColors.Disabled, TextAlign.Center, 0f);
            Button(new Rect(x + 290f, y - 10f, 40f, 38f), ">", SalvoColors.Accent, enabled, more, 16f);
        }

        private void DrawRoom()
        {
            var on = (SalvoOnlineGame)_game;
            RoomStateInfo room = on.Room;
            if (room == null) return;
            Vector2 c = new Vector2(MapW * 0.5f, 520f);
            PanelBox(new Rect(c.x - 760f, c.y - 340f, 1520f, 720f));
            string name = string.IsNullOrWhiteSpace(room.Config.Name) ? "SALVO ROOM" : room.Config.Name;
            _ui.Text($"{name.ToUpperInvariant()}  ·  ROOM {room.Id}", c + new Vector2(0f, 320f), 30f, SalvoColors.Accent, TextAlign.Center, 0f);
            string rules = $"{room.Config.Robots} CANNONS  ·  {(room.Config.Teams ? "TWO SIDES" : "EVERY CANNON FOR ITSELF")}  ·  {(room.Config.BestOf == 1 ? "ONE ROUND" : "BEST OF " + room.Config.BestOf)}  ·  {room.Watchers} WATCHING";
            _ui.Text(rules, c + new Vector2(0f, 285f), 16f, SalvoColors.InkDim, TextAlign.Center, 0f);
            if (room.LastReason.Length > 0)
                _ui.Text($"LAST SERIES: {(room.LastWinnerName.Length > 0 ? room.LastWinnerName.ToUpperInvariant() + " " : "")}{room.LastReason.ToUpperInvariant()}", c + new Vector2(0f, 255f), 18f, SalvoColors.Warn, TextAlign.Center, 0f);

            int mine = on.MySeat;
            float y = c.y + 190f, lx = c.x - 720f;
            for (int i = 0; i < room.Seats.Length; i++)
            {
                SeatInfo s = room.Seats[i];
                Color col = SalvoColors.Of(i);
                _ui.FillRect(new Vector2(lx, y - 14f), new Vector2(lx + 14f, y + 14f), col);
                string team = room.Config.Teams ? (i % 2 == 0 ? "  ·  SIDE A" : "  ·  SIDE B") : "";
                string who = s.Taken ? s.Name.ToUpperInvariant() + (s.Connected ? "" : " (AWAY)") : "OPEN  ·  A COMPUTER GUNNER IF NOBODY SITS";
                _ui.Text(who + team, new Vector2(lx + 30f, y - 8f), 20f, s.Taken ? SalvoColors.Ink : SalvoColors.InkDim, TextAlign.Left, 0f);
                if (s.Taken)
                {
                    string g = s.BotName.Length > 0 ? s.BotName.ToUpperInvariant() : "RANDOM GUNNER";
                    _ui.Text(g, new Vector2(lx + 640f, y - 8f), 18f, SalvoColors.InkDim, TextAlign.Left, 0f);
                    _ui.Text(s.Ready ? "READY" : "", new Vector2(lx + 960f, y - 8f), 18f, SalvoColors.Good, TextAlign.Left, 0f);
                }
                int seat = i;
                if (!s.Taken && on.SignedIn && room.State == 0) Button(new Rect(lx + 1260f, y - 20f, 180f, 44f), mine >= 0 ? "MOVE HERE" : "TAKE SEAT", col, true, () => on.TakeSeat(seat), 16f);
                if (i == mine && room.State == 0)
                {
                    Button(new Rect(lx + 1260f, y - 20f, 180f, 44f), "LEAVE SEAT", SalvoColors.InkDim, true, on.LeaveSeat, 16f);
                    string key = s.Bot;
                    int gi = Array.FindIndex(SalvoGunners.All, p => SalvoGunners.Key(p) == key); // -1 = random
                    Button(new Rect(lx + 590f, y - 20f, 40f, 44f), "<", SalvoColors.Accent, true, () => on.PickGunner(GunnerAt(gi - 1)), 16f);
                    Button(new Rect(lx + 900f, y - 20f, 40f, 44f), ">", SalvoColors.Accent, true, () => on.PickGunner(GunnerAt(gi + 1)), 16f);
                }
                y -= 64f;
            }
            if (mine >= 0)
            {
                string key = room.Seats[mine].Bot;
                SalvoGunnerPersonality? p = null;
                foreach (SalvoGunnerPersonality g in SalvoGunners.All) if (SalvoGunners.Key(g) == key) p = g;
                DrawBlurb(p.HasValue ? SalvoGunners.Blurb(p.Value) : "A random gunner is picked when the series starts.", new Vector2(c.x, c.y - 200f), 1200f, 16f);
                bool ready = room.Seats[mine].Ready;
                Button(new Rect(c.x - 120f, c.y - 320f, 240f, 60f), ready ? "NOT READY" : "READY", ready ? SalvoColors.InkDim : SalvoColors.Good, room.State == 0, () => on.SetReady(!ready), 20f);
            }
            if (on.IsHost && room.State == 0)
            {
                Button(new Rect(c.x + 160f, c.y - 320f, 240f, 60f), "START", SalvoColors.Accent, true, on.Start, 22f);
                MiniStepper(c.x + 420f, c.y - 250f, "CANNONS", room.Config.Robots.ToString(),
                    () => on.UpdateRoom(Math.Max(2, room.Config.Robots - 1), room.Config.BestOf, false), () => on.UpdateRoom(Math.Min(MatchSetup.SalvoMaxSeats, room.Config.Robots + 1), room.Config.BestOf, false), true);
                MiniStepper(c.x + 420f, c.y - 300f, "ROUNDS", room.Config.BestOf.ToString(),
                    () => on.UpdateRoom(room.Config.Robots, Next(BestOfChoices, room.Config.BestOf, -1), room.Config.Teams), () => on.UpdateRoom(room.Config.Robots, Next(BestOfChoices, room.Config.BestOf, 1), room.Config.Teams), true);
            }
            Button(new Rect(c.x - 740f, c.y - 320f, 240f, 60f), "LEAVE ROOM", SalvoColors.InkDim, true, on.LeaveRoom, 18f);
        }

        /// <summary>The gunner key at a picker position: -1 is random (""), wrapping around the roster.</summary>
        private static string GunnerAt(int i)
        {
            int n = SalvoGunners.All.Length + 1;
            int k = ((i + 1) % n + n) % n - 1;
            return k < 0 ? "" : SalvoGunners.Key(SalvoGunners.All[k]);
        }
    }
}
