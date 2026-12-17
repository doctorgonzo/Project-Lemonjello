using System;
using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Salvo;
using Coachbots.Viewer;
using UnityEngine;

namespace Coachbots.SalvoViewer
{
    /// <summary>Playing: the shot clock and wind on top; radio, order box, weapon picker and feed below; the shop and results over the field.</summary>
    public sealed partial class SalvoViewer
    {
        /// <summary>The weapon picker, in order (F1 to F8).</summary>
        private static readonly SalvoItem[] PickerItems =
        {
            SalvoItem.Basic, SalvoItem.Heavy, SalvoItem.Nuke, SalvoItem.Cluster, SalvoItem.DirtBall, SalvoItem.DirtWall, SalvoItem.RepairKit, SalvoItem.Digout,
        };

        private static readonly SalvoItem[] ShopItems =
        {
            SalvoItem.Heavy, SalvoItem.Nuke, SalvoItem.Cluster, SalvoItem.DirtBall, SalvoItem.DirtWall,
            SalvoItem.LightShield, SalvoItem.HeavyShield, SalvoItem.RepairKit, SalvoItem.Parachute, SalvoItem.Digout,
        };

        private static string ItemName(SalvoItem item)
        {
            switch (item)
            {
                case SalvoItem.Basic: return "SHELL";
                case SalvoItem.Heavy: return "HEAVY SHELL";
                case SalvoItem.Nuke: return "NUKE";
                case SalvoItem.Cluster: return "CLUSTER";
                case SalvoItem.DirtBall: return "DIRT BALL";
                case SalvoItem.DirtWall: return "DIRT WALL";
                case SalvoItem.RepairKit: return "REPAIR KIT";
                case SalvoItem.Digout: return "DIGOUT";
                case SalvoItem.Parachute: return "PARACHUTE";
                case SalvoItem.LightShield: return "LIGHT SHIELD";
                case SalvoItem.HeavyShield: return "HEAVY SHIELD";
                default: return item.ToString().ToUpperInvariant();
            }
        }

        private static string ItemBlurb(SalvoItem item)
        {
            switch (item)
            {
                case SalvoItem.Heavy: return "TWICE THE BLAST";
                case SalvoItem.Nuke: return "A HUGE BLAST";
                case SalvoItem.Cluster: return "SPLITS IN FIVE AT THE TOP";
                case SalvoItem.DirtBall: return "PILES DIRT WHERE IT LANDS";
                case SalvoItem.DirtWall: return "A WALL IN FRONT OF YOU";
                case SalvoItem.LightShield: return "SOAKS DAMAGE THIS ROUND";
                case SalvoItem.HeavyShield: return "SOAKS MORE DAMAGE";
                case SalvoItem.RepairKit: return "HEALS INSTEAD OF A SHOT";
                case SalvoItem.Parachute: return "NO FALL DAMAGE, ONCE";
                case SalvoItem.Digout: return "CLEARS DIRT OFF YOU";
                default: return "";
            }
        }

        private float ClockLeft => _game is SalvoOnlineGame on ? on.SecondsLeft(Now) : _game.State.SecondsLeft;

        private void DrawPlay()
        {
            SalvoMirror m = _game.Mirror;
            SalvoStateInfo s = _game.State;
            Rect view = View;
            if (m != null)
            {
                UpdateFollow(m.Match);
                PushCamera();
                DrawLand(_world, m.Match, m.Round.Seed);
                for (int i = 0; i < m.Match.Cannons.Count; i++) DrawCannon(_world, m.Match.Cannons[i], i, BarrelAngle(m.Match, i), i == _game.Me);
                DrawShells(_world, m.Match);
                DrawFx(_world);
                DrawCannonLabels(_world, m.Match);
                DrawAimPreview(_world, m.Match);
                _world.PopTransform();
            }
            else DrawBackdrop();
            _world.FillRect(new Vector2(view.xMin, view.yMin), new Vector2(view.xMax, 0f), SalvoColors.Ground);

            DrawTopBand(s);
            DrawBottomPanel(s, m);
            if (s.Phase == SalvoRoomPhase.Shop) DrawShop(s);
            else if (s.Phase == SalvoRoomPhase.Over) DrawOver(s);
            else if (m == null) _ui.Text("WAITING FOR THE ROUND...", new Vector2(MapW * 0.5f, 520f), 26f, SalvoColors.Ink, TextAlign.Center, 0f);
            if (_game.GunnerNote.Length > 0) _ui.Text(_game.GunnerNote, new Vector2(MapW * 0.5f, MapH - 120f), 15f, SalvoColors.Warn, TextAlign.Center, 0f);
        }

        // ------------------------------------------------------------ top band

        private void DrawTopBand(SalvoStateInfo s)
        {
            float cx = MapW * 0.5f, y = MapH + 20f;
            string big, small = "";
            Color col = SalvoColors.Ink;
            switch (s.Phase)
            {
                case SalvoRoomPhase.Clock:
                    float left = ClockLeft;
                    big = Mathf.CeilToInt(left).ToString();
                    col = left <= 3f ? SalvoColors.Bad : SalvoColors.Ink;
                    small = _game.CanSpeak ? "CALL YOUR SHOT" : "SHOT CLOCK";
                    break;
                case SalvoRoomPhase.Grace: big = "..."; small = "WAITING FOR THE GUNNERS"; col = SalvoColors.Warn; break;
                case SalvoRoomPhase.Flying: big = "FIRE"; small = "SHELLS IN THE AIR"; col = SalvoColors.Accent; break;
                case SalvoRoomPhase.Shop: big = "SHOP"; small = "BETWEEN ROUNDS"; break;
                case SalvoRoomPhase.Over: big = "OVER"; break;
                default: big = ""; break;
            }
            _ui.FillRect(new Vector2(cx - 150f, y - 10f), new Vector2(cx + 150f, y + 74f), NeonPalette.WithAlpha(SalvoColors.Panel, 0.75f));
            _ui.Text(big, new Vector2(cx, y + 26f), 42f, col, TextAlign.Center, 0f);
            _ui.Text(small, new Vector2(cx, y + 2f), 14f, SalvoColors.InkDim, TextAlign.Center, 0f);

            // Wind: an arrow and its strength.
            float wx = cx + 330f, wy = y + 40f;
            float wind = s.Wind;
            _ui.Text("WIND", new Vector2(wx, wy + 16f), 14f, SalvoColors.InkDim, TextAlign.Center, 0f);
            float len = 20f + Mathf.Abs(wind) * 9f;
            float dir = Mathf.Sign(wind == 0f ? 1f : wind);
            if (Mathf.Abs(wind) < 0.05f) _ui.Text("CALM", new Vector2(wx, wy - 14f), 18f, SalvoColors.Ink, TextAlign.Center, 0f);
            else
            {
                Vector2 a = new Vector2(wx - dir * len * 0.5f, wy - 6f), b = new Vector2(wx + dir * len * 0.5f, wy - 6f);
                _ui.Line(a, b, 5f, SalvoColors.Ink, 0f);
                _ui.FillPolygon(new[] { b + new Vector2(dir * 12f, 0f), b + new Vector2(0f, 9f), b + new Vector2(0f, -9f) }, SalvoColors.Ink);
                _ui.Text(Mathf.Abs(wind).ToString("0.0"), new Vector2(wx, wy - 36f), 16f, SalvoColors.Ink, TextAlign.Center, 0f);
            }

            // Round and wins on the left, money on the right.
            string round = s.Round > 0 ? $"ROUND {s.Round}{(s.BestOf > 1 ? " OF BEST " + s.BestOf : "")}  ·  VOLLEY {s.Turn}" : "";
            _ui.Text(round, new Vector2(20f, MapH + 66f), 18f, SalvoColors.Ink, TextAlign.Left, 0f);
            _ui.Text($"F9 CAMERA: {(_follow ? "FOLLOW" : "WHOLE MAP")}  ·  F10 SOUND: {(_audio != null && _audio.mute ? "OFF" : "ON")}", new Vector2(20f, MapH + 12f), 13f, SalvoColors.InkDim, TextAlign.Left, 0f);
            if (s.BestOf > 1)
            {
                string wins = "";
                foreach (SalvoPlayerInfo p in s.Players) wins += $"{p.Name.ToUpperInvariant()} {p.Wins}   ";
                _ui.Text("WINS  " + wins, new Vector2(20f, MapH + 38f), 15f, SalvoColors.InkDim, TextAlign.Left, 0f);
            }
            if (_game.Me >= 0 && _game.Me < s.Players.Length)
            {
                _ui.Text("$" + s.Players[_game.Me].Money, new Vector2(MapW - 20f, MapH + 66f), 22f, SalvoColors.Accent, TextAlign.Right, 0f);
                string gun = SalvoGame.GunnerTitle(s.Players[_game.Me].Gunner).ToUpperInvariant();
                _ui.Text("YOUR GUNNER: " + gun, new Vector2(MapW - 20f, MapH + 38f), 15f, SalvoColors.InkDim, TextAlign.Right, 0f);
            }
            else _ui.Text("WATCHING", new Vector2(MapW - 20f, MapH + 66f), 20f, SalvoColors.InkDim, TextAlign.Right, 0f);
        }

        // ------------------------------------------------------------ bottom panel

        private void DrawBottomPanel(SalvoStateInfo s, SalvoMirror m)
        {
            Rect panel = new Rect(0f, -PanelH, MapW, PanelH - 6f);
            _ui.FillRect(panel.min, panel.max, NeonPalette.WithAlpha(SalvoColors.Panel, 0.96f));
            _ui.FillRect(new Vector2(0f, -8f), new Vector2(MapW, -6f), SalvoColors.PanelEdge);

            // Radio and the order box (left).
            float lx = 20f;
            _ui.Text("RADIO", new Vector2(lx, -36f), 15f, SalvoColors.InkDim, TextAlign.Left, 0f);
            List<SalvoLogLine> radio = _game.Radio;
            float ry = -60f;
            for (int i = Math.Max(0, radio.Count - 3); i < radio.Count; i++)
            {
                SalvoLogLine l = radio[i];
                _ui.Text(Clip(l.Text, 80), new Vector2(lx, ry), 15f, l.Dim ? SalvoColors.InkDim : l.Cannon >= 0 ? SalvoColors.Of(l.Cannon) : SalvoColors.Ink, TextAlign.Left, 0f);
                ry -= 24f;
            }
            Rect box = new Rect(lx, -PanelH + 14f, 860f, 46f);
            bool speak = _game.CanSpeak;
            _ui.FillRect(box.min, box.max, speak ? new Color(0.13f, 0.11f, 0.2f) : new Color(0.09f, 0.08f, 0.13f));
            Frame(_ui, box, speak ? SalvoColors.Accent : SalvoColors.PanelEdge, 2f);
            string prompt = speak ? (_input.Length > 0 ? _input.ToString() : "TYPE YOUR ORDER, ENTER TO SEND (\"A BIT MORE POWER\", \"LOB IT HIGHER\")")
                : _game.Me < 0 ? "YOU ARE WATCHING" : m != null && _game.Me < m.Match.Cannons.Count && !m.Match.Cannons[_game.Me].Alive ? "YOUR CANNON IS OUT THIS ROUND"
                : "WAIT FOR THE SHOT CLOCK";
            bool caret = speak && ((int)(Now * 2f) % 2 == 0);
            _ui.Text(Clip(prompt, 84) + (caret && _input.Length > 0 ? "_" : ""), new Vector2(box.xMin + 14f, box.center.y - 7f), 16f,
                speak && _input.Length > 0 ? SalvoColors.Ink : SalvoColors.InkDim, TextAlign.Left, 0f);
            if (s.Me >= 0)
                _ui.Text($"AIM  {s.MyAngle:0} DEG  ·  {s.MyPower:0}% POWER", new Vector2(box.xMax, -36f), 15f, SalvoColors.Ink, TextAlign.Right, 0f);

            // The weapon picker (middle).
            float px = 920f, py = -PanelH + 16f, bw = 116f, bh = 150f;
            for (int i = 0; i < PickerItems.Length; i++)
            {
                SalvoItem item = PickerItems[i];
                int count = item == SalvoItem.Basic ? -1 : (s.Me >= 0 && s.Me < s.Players.Length ? s.Players[s.Me].Items[(int)item] : 0);
                bool have = item == SalvoItem.Basic || count > 0;
                bool picked = s.Me >= 0 && s.MyItem == item;
                Rect r = new Rect(px + i * (bw + 8f), py, bw, bh);
                bool enabled = have && s.Me >= 0 && s.Phase == SalvoRoomPhase.Clock;
                Color col = picked ? SalvoColors.Accent : SalvoColors.PanelEdge;
                _ui.FillRect(r.min, r.max, picked ? NeonPalette.WithAlpha(SalvoColors.Accent, 0.22f) : new Color(0.1f, 0.09f, 0.16f));
                Frame(_ui, r, col, picked ? 3f : 1.5f);
                _ui.Text("F" + (i + 1), new Vector2(r.xMin + 8f, r.yMax - 22f), 13f, SalvoColors.InkDim, TextAlign.Left, 0f);
                DrawItemIcon(_ui, item, new Vector2(r.center.x, r.yMax - 62f), have ? SalvoColors.Ink : SalvoColors.Disabled);
                _ui.Text(ItemName(item), new Vector2(r.center.x, r.yMin + 40f), 13f, have ? SalvoColors.Ink : SalvoColors.Disabled, TextAlign.Center, 0f);
                _ui.Text(count < 0 ? "ALWAYS" : "x" + count, new Vector2(r.center.x, r.yMin + 14f), 14f, have ? SalvoColors.InkDim : SalvoColors.Disabled, TextAlign.Center, 0f);
                SalvoItem it = item;
                if (enabled) _hits.Add((r, () => _game.PickItem(it)));
            }

            // The volley feed (right): what everyone said, once the volley fired.
            float fx = 1920f;
            _ui.Text("LAST VOLLEY", new Vector2(fx, -36f), 15f, SalvoColors.InkDim, TextAlign.Left, 0f);
            List<SalvoLogLine> feed = _game.Feed;
            float fy = -60f;
            for (int i = Math.Max(0, feed.Count - 6); i < feed.Count; i++)
            {
                SalvoLogLine l = feed[i];
                _ui.Text(Clip(l.Text, 40), new Vector2(fx, fy), 13f, l.Dim ? SalvoColors.InkDim : SalvoColors.Of(l.Cannon), TextAlign.Left, 0f);
                fy -= 22f;
            }
        }

        private static string Clip(string s, int max) => s == null ? "" : s.Length <= max ? s : s.Substring(0, max - 3) + "...";

        /// <summary>A small picture of an item for the picker and shop.</summary>
        private static void DrawItemIcon(NeonCanvas c, SalvoItem item, Vector2 at, Color col)
        {
            switch (item)
            {
                case SalvoItem.Basic: c.FillCircle(at, 8f, col, 16); break;
                case SalvoItem.Heavy: c.FillCircle(at, 12f, col, 18); break;
                case SalvoItem.Nuke: c.FillCircle(at, 15f, col, 20); c.FillCircle(at, 6f, SalvoColors.Bad, 12); break;
                case SalvoItem.Cluster:
                    for (int k = 0; k < 5; k++) c.FillCircle(at + NeonCanvas.Dir(90f + k * 72f) * 11f, 5f, col, 10);
                    break;
                case SalvoItem.DirtBall: c.FillCircle(at, 11f, SalvoColors.Dirt, 16); break;
                case SalvoItem.DirtWall: c.FillRect(at + new Vector2(-6f, -16f), at + new Vector2(6f, 16f), SalvoColors.Dirt); break;
                case SalvoItem.RepairKit:
                    c.FillRect(at + new Vector2(-14f, -4f), at + new Vector2(14f, 4f), SalvoColors.Good);
                    c.FillRect(at + new Vector2(-4f, -14f), at + new Vector2(4f, 14f), SalvoColors.Good);
                    break;
                case SalvoItem.Digout: c.Line(at + new Vector2(-12f, -12f), at + new Vector2(10f, 10f), 5f, col, 0f); c.FillRect(at + new Vector2(6f, 6f), at + new Vector2(16f, 16f), col); break;
                case SalvoItem.Parachute: c.FillSector(at, 16f, 0f, 180f, col, col, 16); c.Line(at, at + new Vector2(0f, -14f), 2f, col, 0f); break;
                case SalvoItem.LightShield: c.Circle(at, 14f, 3f, SalvoColors.Cannons[0], 0f, 24); break;
                case SalvoItem.HeavyShield: c.Circle(at, 14f, 6f, SalvoColors.Cannons[0], 0f, 24); break;
            }
        }

        // ------------------------------------------------------------ shop and results

        private void DrawShop(SalvoStateInfo s)
        {
            Vector2 c = new Vector2(MapW * 0.5f, 470f);
            Rect r = new Rect(c.x - 820f, c.y - 330f, 1640f, 690f);
            PanelBox(r);
            int me = s.Me;
            string title = s.Round > 0 && s.RoundWinners.Length > 0 ? RoundLine(s, s.RoundWinners.Length - 1) : "BEFORE THE FIRST ROUND";
            _ui.Text("SHOP", new Vector2(c.x, r.yMax - 52f), 36f, SalvoColors.Accent, TextAlign.Center, 0f);
            _ui.Text(title, new Vector2(c.x, r.yMax - 86f), 18f, SalvoColors.Ink, TextAlign.Center, 0f);
            if (me < 0 || me >= s.Players.Length)
            {
                _ui.Text("THE PLAYERS ARE SHOPPING", new Vector2(c.x, c.y), 22f, SalvoColors.InkDim, TextAlign.Center, 0f);
                return;
            }
            SalvoPlayerInfo p = s.Players[me];
            var cfg = new SalvoConfig();
            _ui.Text($"YOUR MONEY  ${p.Money}", new Vector2(r.xMin + 40f, r.yMax - 52f), 22f, SalvoColors.Accent, TextAlign.Left, 0f);
            if (p.Shield > 0f) _ui.Text($"SHIELD FOR THE ROUND: {p.Shield:0}", new Vector2(r.xMin + 40f, r.yMax - 84f), 16f, SalvoColors.Cannons[0], TextAlign.Left, 0f);
            for (int i = 0; i < ShopItems.Length; i++)
            {
                SalvoItem item = ShopItems[i];
                int col = i % 2, row = i / 2;
                Rect b = new Rect(r.xMin + 40f + col * 790f, r.yMax - 190f - row * 90f, 770f, 78f);
                _ui.FillRect(b.min, b.max, new Color(0.1f, 0.09f, 0.16f));
                Frame(_ui, b, SalvoColors.PanelEdge, 1.5f);
                DrawItemIcon(_ui, item, new Vector2(b.xMin + 44f, b.center.y), SalvoColors.Ink);
                _ui.Text(ItemName(item), new Vector2(b.xMin + 90f, b.center.y + 6f), 18f, SalvoColors.Ink, TextAlign.Left, 0f);
                _ui.Text(ItemBlurb(item), new Vector2(b.xMin + 90f, b.center.y - 20f), 13f, SalvoColors.InkDim, TextAlign.Left, 0f);
                bool shield = item == SalvoItem.LightShield || item == SalvoItem.HeavyShield;
                string owned = shield ? "" : "OWN " + p.Items[(int)item];
                _ui.Text(owned, new Vector2(b.xMin + 470f, b.center.y - 6f), 15f, SalvoColors.InkDim, TextAlign.Right, 0f);
                int price = cfg.Price(item);
                SalvoItem it = item;
                Button(new Rect(b.xMax - 270f, b.yMin + 14f, 250f, 50f), "BUY  $" + price, SalvoColors.Accent, p.Money >= price, () => _game.Buy(it), 17f);
            }
            // Who's ready (online), and the button that ends shopping.
            float wy = r.yMin + 40f;
            string others = "";
            for (int i = 0; i < s.Players.Length; i++)
                if (i != me && !s.Players[i].Computer) others += s.Players[i].Name.ToUpperInvariant() + (s.Players[i].Ready ? " READY   " : " SHOPPING   ");
            if (others.Length > 0) _ui.Text(others, new Vector2(r.xMin + 40f, wy + 20f), 15f, SalvoColors.InkDim, TextAlign.Left, 0f);
            if (_game.Online && ClockLeft > 0f) _ui.Text($"SHOP CLOSES IN {Mathf.CeilToInt(ClockLeft)} S", new Vector2(c.x, wy + 20f), 16f, SalvoColors.InkDim, TextAlign.Center, 0f);
            Button(new Rect(r.xMax - 340f, r.yMin + 20f, 300f, 60f), p.Ready ? "WAITING..." : "READY  (ENTER)", SalvoColors.Good, true, () => _game.SetReady(!p.Ready), 20f, p.Ready);
        }

        /// <summary>"ROUND 2: BLUE WON" for a finished round.</summary>
        private static string RoundLine(SalvoStateInfo s, int round)
        {
            int w = s.RoundWinners[round];
            return $"ROUND {round + 1}: " + (w < 0 ? "A DRAW" : WinnerName(s, w) + " WON");
        }

        /// <summary>A winning team's name: its players' names (a cannon index in free-for-all).</summary>
        private static string WinnerName(SalvoStateInfo s, int team)
        {
            var names = new List<string>();
            for (int i = 0; i < s.Players.Length; i++)
                if ((s.Players[i].Team < 0 ? i : s.Players[i].Team) == team) names.Add(s.Players[i].Name.ToUpperInvariant());
            return names.Count > 0 ? string.Join(" & ", names) : "TEAM " + team;
        }

        private void DrawOver(SalvoStateInfo s)
        {
            Vector2 c = new Vector2(MapW * 0.5f, 520f);
            Rect r = new Rect(c.x - 520f, c.y - 220f, 1040f, 440f);
            PanelBox(r);
            bool won = s.Winner >= 0 && s.Me >= 0 && s.Me < s.Players.Length && (s.Players[s.Me].Team < 0 ? s.Me : s.Players[s.Me].Team) == s.Winner;
            string head = s.Winner < 0 ? "A DRAW" : won ? "YOU WIN" : WinnerName(s, s.Winner) + " WINS";
            _ui.Text(head, new Vector2(c.x, r.yMax - 90f), 52f, won ? SalvoColors.Good : SalvoColors.Accent, TextAlign.Center, 0f);
            float y = r.yMax - 150f;
            for (int i = 0; i < s.RoundWinners.Length && i < 7; i++) { _ui.Text(RoundLine(s, i), new Vector2(c.x, y), 18f, SalvoColors.Ink, TextAlign.Center, 0f); y -= 28f; }
            if (_game is SalvoLocalGame)
            {
                Button(new Rect(c.x - 320f, r.yMin + 30f, 300f, 64f), "PLAY AGAIN", SalvoColors.Good, true, StartLocal, 22f);
                Button(new Rect(c.x + 20f, r.yMin + 30f, 300f, 64f), "SETUP", SalvoColors.InkDim, true, () => { EndGame(); _screen = Screen.LocalSetup; }, 20f);
            }
            else Button(new Rect(c.x - 150f, r.yMin + 30f, 300f, 64f), "BACK TO THE ROOM", SalvoColors.Accent, true, () => _overSeen = true, 20f);
        }
    }
}
