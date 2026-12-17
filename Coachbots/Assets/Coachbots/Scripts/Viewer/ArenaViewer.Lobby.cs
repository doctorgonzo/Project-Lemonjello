using Coachbots.Audio;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Playing online: sign in (Google or Discord in the browser, or a typed name on a test server), the public room list,
    /// and the room screen with seats, bot picks, ready and the host's rules (multiplayer phase 3).
    /// </summary>
    public sealed partial class ArenaViewer
    {
        // Sign-in.
        private AuthClient _auth;
        private Task<string[]> _providersTask;
        private Task<SignInResult> _signInTask;
        private string _signInMsg = "";
        private readonly StringBuilder _devName = new StringBuilder();
        private string _sessionToken;

        // Lobby and room.
        private List<RoomInfo> _lobbyRooms = new List<RoomInfo>();
        private float _lobbyNextList, _reconnectAt;
        private RoomStateInfo _room;
        private string _rejoinRoom;
        /// <summary>We asked the server for a room (create, join); a room state in the lobby is only taken when we did.</summary>
        private bool _expectRoom;
        private float _roomMatchOverSince = -1f;
        /// <summary>True when the room screen is shown over a finished match (Enter, or a few seconds after the end).</summary>
        private bool _roomScreenOverMatch;

        private static (int robots, bool teams)[] Modes => new[] { (2, false), (3, false), (4, false), (4, true) };
        private static int ModeOf(RoomConfig c) => c.Teams ? 3 : c.Robots - 2;
        private static string ModeLabel(int robots, bool teams) => ModeName(teams ? ModeTeams : robots == 2 ? ModeDuel : robots == 3 ? ModeFfa3 : ModeFfa4);

        private void PlayOnline()
        {
            _serverEditOpen = false;
            (string token, string name) = LoadSession();
            if (token != null) GoLobby(token);
            else OpenSignIn("");
        }

        // ============================================================ sign-in

        private void OpenSignIn(string message)
        {
            StopOnline();
            CloseSignIn();
            _screen = NetScreen.SignIn;
            _match = null; _mirror = null; _room = null;
            _cfg = new ArenaConfig();
            _auth = new AuthClient(ServerBase);
            _providersTask = _auth.GetProviders();
            _signInMsg = message ?? "";
            if (_devName.Length == 0) _devName.Append(LoadSession().name ?? "");
        }

        private void CloseSignIn()
        {
            _auth?.Dispose();
            _auth = null;
            _signInTask = null;
            _providersTask = null;
        }

        private string[] Providers => _providersTask != null && _providersTask.Status == TaskStatus.RanToCompletion ? _providersTask.Result : Array.Empty<string>();
        private bool DevSignInOffered => Array.IndexOf(Providers, "dev") >= 0;

        private void BrowserSignIn(string provider)
        {
            if (_auth == null || _signInTask != null) return;
            string url = _auth.BeginBrowserSignIn(provider, out _signInTask);
            Application.OpenURL(url);
            _signInMsg = "";
        }

        private void DevSignIn()
        {
            if (_auth == null || _signInTask != null) return;
            string name = _devName.ToString().Trim();
            if (name.Length == 0) { _signInMsg = "TYPE A NAME FIRST"; Sfx(SfxId.Error); return; }
            _signInTask = _auth.DevSignIn(name);
            _signInMsg = "";
        }

        private void UpdateSignIn()
        {
            if (_signInTask != null && _signInTask.IsCompleted)
            {
                SignInResult r = _signInTask.Status == TaskStatus.RanToCompletion ? _signInTask.Result
                    : SignInResult.Fail("can't reach the server");
                _signInTask = null;
                if (r.Ok)
                {
                    SaveSession(r.Token, r.Name);
                    if (_signInForSalvo)
                    {
                        _signInForSalvo = false;
                        CloseSignIn();
                        if (SalvoLaunch.OpenOnline(ServerBase, r.Token, r.Name)) return;
                    }
                    GoLobby(r.Token);
                    return;
                }
                _signInMsg = (r.Error == "access_denied" ? "SIGN-IN CANCELLED" : "SIGN-IN FAILED: " + r.Error).ToUpperInvariant();
                _auth?.Cancel();
            }
            Keyboard k = Keyboard.current;
            if (k != null)
            {
                if (k.escapeKey.wasPressedThisFrame)
                {
                    if (_signInTask != null) { _auth?.Cancel(); _signInTask = null; _signInMsg = "SIGN-IN CANCELLED"; }
                    else EnterTitle();
                    return;
                }
                bool enter = k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame;
                if (enter && DevSignInOffered) DevSignIn();
                else if (enter && _providersTask != null && _providersTask.IsCompleted && _providersTask.Status != TaskStatus.RanToCompletion) { OpenSignIn(""); return; }
            }
            ClickNetHits();
        }

        /// <summary>Typing on the sign-in screen goes into the test name box.</summary>
        private bool NetTextInput(char ch)
        {
            if (ServerEditTextInput(ch)) return true;
            if (OnlineCoachTextInput(ch)) return true;
            if (_screen != NetScreen.SignIn) return false;
            if (!DevSignInOffered || _signInTask != null) return true;
            if (ch == '\b') { if (_devName.Length > 0) _devName.Length--; return true; }
            if (char.IsControl(ch) || _devName.Length >= 20) return true;
            _devName.Append(char.ToUpperInvariant(ch));
            return true;
        }

        private void DrawSignIn()
        {
            _netHits.Clear();
            float w = _cfg.ArenaWidth;
            float cx = w * 0.5f;
            _canvas.Text("PLAY ONLINE", new Vector2(cx, 790f), 30f, NeonPalette.Bright, TextAlign.Center, 1.2f);
            _canvas.Text("SIGN IN TO TAKE A SEAT  ·  WATCHING NEEDS NO ACCOUNT", new Vector2(cx, 760f), 10f, NeonPalette.TextDim, TextAlign.Center, 0.2f);

            float y = 620f;
            if (_providersTask == null || !_providersTask.IsCompleted)
                _canvas.Text("ASKING THE SERVER HOW TO SIGN IN", new Vector2(cx, y), 12f, NeonPalette.Text, TextAlign.Center, 0.4f);
            else if (_providersTask.Status != TaskStatus.RanToCompletion)
            {
                _canvas.Text("CAN'T REACH " + ServerLabel, new Vector2(cx, y + 20f), 14f, NeonPalette.Amber, TextAlign.Center, 0.6f);
                _canvas.Text("CHECK THE ADDRESS WITH YOUR HOST, OR THE SERVER MAY BE OFF RIGHT NOW", new Vector2(cx, y - 6f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
                NetButton(new Rect(cx - 250f, y - 80f, 240f, 50f), "TRY AGAIN", NeonPalette.Bright, true, () => OpenSignIn(""), true);
                NetButton(new Rect(cx + 10f, y - 80f, 240f, 50f), "CHANGE SERVER", NeonPalette.Amber, true, OpenServerEdit);
            }
            else
            {
                bool any = false;
                bool waiting = _signInTask != null;
                foreach (string p in Providers)
                {
                    if (p == "dev") continue;
                    any = true;
                    string label = p == "google" ? "SIGN IN WITH GOOGLE" : p == "discord" ? "SIGN IN WITH DISCORD" : "SIGN IN WITH " + p.ToUpperInvariant();
                    Color c = p == "google" ? NeonPalette.Teams[0] : NeonPalette.Teams[1];
                    string provider = p;
                    NetButton(new Rect(cx - 200f, y - 25f, 400f, 54f), label, c, !waiting, () => BrowserSignIn(provider));
                    y -= 80f;
                }
                if (DevSignInOffered)
                {
                    y -= 10f;
                    _canvas.Text("TEST SERVER  ·  TYPE ANY NAME", new Vector2(cx, y + 18f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
                    Rect box = new Rect(cx - 200f, y - 40f, 250f, 46f);
                    _canvas.FillRect(box.min, box.max, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.8f));
                    _canvas.Rect(box.min, box.max, 1.4f, NeonPalette.WithAlpha(NeonPalette.Amber, 0.8f), 0.4f);
                    bool caret = !waiting && (int)(Time.unscaledTime * 2f) % 2 == 0;
                    _canvas.Text(_devName + (caret ? "_" : ""), new Vector2(box.xMin + 12f, box.center.y - 6f), 13f, NeonPalette.Bright, TextAlign.Left, 0.4f);
                    NetButton(new Rect(cx + 60f, y - 40f, 140f, 46f), "SIGN IN", NeonPalette.Amber, !waiting, DevSignIn, false, 12f);
                    y -= 70f;
                    any = true;
                }
                if (!any) _canvas.Text("SIGN-IN ISN'T SET UP ON THIS SERVER YET", new Vector2(cx, y), 12f, NeonPalette.Amber, TextAlign.Center, 0.4f);
                if (waiting)
                    _canvas.Text("FINISH SIGNING IN IN YOUR BROWSER  ·  ESC CANCEL", new Vector2(cx, y - 20f), 11f, NeonPalette.Energy, TextAlign.Center, 0.4f);
            }
            if (_signInMsg.Length > 0) _canvas.Text(_signInMsg, new Vector2(cx, 200f), 11f, NeonPalette.Amber, TextAlign.Center, 0.4f);
            DrawServerBar(40f, _signInTask == null);
            _canvas.Text("ESC BACK", new Vector2(w - 20f, 20f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
        }

        // ============================================================ lobby

        private void GoLobby(string token)
        {
            CloseSignIn();
            _sessionToken = token;
            _screen = NetScreen.Lobby;
            _match = null; _mirror = null; _room = null;
            _cfg = new ArenaConfig();
            _lobbyRooms = new List<RoomInfo>();
            _expectRoom = false;
            Connect(token);
            _everWelcomed = false;
            _lobbyUnreachable = false;
        }

        /// <summary>
        /// The first connection to this server failed: the room list says CAN'T REACH with TRY AGAIN and CHANGE SERVER and
        /// stops there (designer 2026-12-16). A connection that worked and then dropped reconnects by itself instead.
        /// </summary>
        private bool _lobbyUnreachable;

        private void SignOut()
        {
            string token = _sessionToken;
            SaveSession(null, null);
            _sessionToken = null;
            if (token != null)
            {
                var a = new AuthClient(ServerBase);
                _ = a.SignOut(token).ContinueWith(_ => a.Dispose());
            }
            EnterTitle();
        }

        private void UpdateLobby()
        {
            PumpNet();
            if (_screen != NetScreen.Lobby) return;
            Keyboard k = Keyboard.current;
            if (!_everWelcomed && !_reconnecting && (_net == null || _net.Closed)) _lobbyUnreachable = true;
            if (_lobbyUnreachable)
            {
                if (k != null && k.escapeKey.wasPressedThisFrame) { EnterTitle(); return; }
                if (k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)) { GoLobby(_sessionToken); return; }
                ClickNetHits();
                return;
            }
            KeepConnected(); // ArenaViewer.Net.cs
            if (_screen != NetScreen.Lobby) return;
            if (_welcomed && Time.unscaledTime > _lobbyNextList) { _net.Send(Codec.ListRooms()); _lobbyNextList = Time.unscaledTime + 2f; }
            if (k != null && k.escapeKey.wasPressedThisFrame) { EnterTitle(); return; }
            ClickNetHits();
        }

        private void CreateRoom()
        {
            if (!_welcomed) return;
            string name = (_myName ?? "PLAYER").ToUpperInvariant() + "'S ROOM";
            if (name.Length > 40) name = name.Substring(0, 40);
            ExpectRoom();
            _net.Send(Codec.CreateRoom(new RoomConfig { Name = name }));
        }

        private void JoinRoom(string id)
        {
            if (!_welcomed) return;
            ExpectRoom();
            _net.Send(Codec.Watch(id));
        }

        /// <summary>We're about to ask for a room: what the server sends from here on belongs to it.</summary>
        private void ExpectRoom()
        {
            _expectRoom = true;
            _earlyReveal = _earlyCoach = _earlyOrders = false;
        }

        private void DrawLobby()
        {
            _netHits.Clear();
            float w = _cfg.ArenaWidth;
            float cx = w * 0.5f;
            _canvas.Text("ONLINE ROOMS", new Vector2(cx, 820f), 30f, NeonPalette.Bright, TextAlign.Center, 1.2f);
            if (_lobbyUnreachable)
            {
                _canvas.Text("CAN'T REACH " + ServerLabel, new Vector2(cx, 640f), 14f, NeonPalette.Amber, TextAlign.Center, 0.6f);
                _canvas.Text("CHECK THE ADDRESS WITH YOUR HOST, OR THE SERVER MAY BE OFF RIGHT NOW", new Vector2(cx, 614f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
                NetButton(new Rect(cx - 250f, 540f, 240f, 50f), "TRY AGAIN", NeonPalette.Bright, true, () => GoLobby(_sessionToken), true);
                NetButton(new Rect(cx + 10f, 540f, 240f, 50f), "CHANGE SERVER", NeonPalette.Amber, true, OpenServerEdit);
                NetButton(new Rect(40f, 40f, 180f, 40f), "SIGN OUT", NeonPalette.TextDim, true, SignOut, false, 10f);
                DrawServerBar(236f, true);
                _canvas.Text("ENTER TRY AGAIN  ·  ESC TITLE MENU", new Vector2(w - 20f, 20f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
                DrawNetNote(w);
                return;
            }
            string who = _welcomed ? $"SIGNED IN AS {(_myName ?? "").ToUpperInvariant()}" : _net != null && _net.Closed ? (_net.Failure ?? "disconnected").ToUpperInvariant() + "  ·  RETRYING" : "CONNECTING TO THE SERVER";
            _canvas.Text(who, new Vector2(cx, 790f), 10f, _net != null && _net.Closed ? NeonPalette.Amber : NeonPalette.TextDim, TextAlign.Center, 0.2f);

            // Column heads.
            float left = 140f, right = w - 140f, top = 730f, rowH = 46f;
            Color head = NeonPalette.TextDim;
            _canvas.Text("ROOM", new Vector2(left + 14f, top), 9f, head, TextAlign.Left, 0.1f);
            _canvas.Text("HOST", new Vector2(left + 520f, top), 9f, head, TextAlign.Left, 0.1f);
            _canvas.Text("MODE", new Vector2(left + 740f, top), 9f, head, TextAlign.Left, 0.1f);
            _canvas.Text("PLAYERS", new Vector2(left + 960f, top), 9f, head, TextAlign.Left, 0.1f);
            _canvas.Text("STATUS", new Vector2(right - 14f, top), 9f, head, TextAlign.Right, 0.1f);

            float y = top - 16f;
            int shown = 0;
            foreach (RoomInfo r in _lobbyRooms)
            {
                if (shown >= 10) break;
                Rect row = new Rect(left, y - rowH, right - left, rowH - 6f);
                bool playing = r.State == 1;
                Color c = playing ? NeonPalette.Energy : NeonPalette.Text;
                _canvas.FillRect(row.min, row.max, NeonPalette.WithAlpha(c, 0.05f));
                _canvas.Rect(row.min, row.max, 1.2f, NeonPalette.WithAlpha(c, 0.5f), 0.3f);
                float ty = row.center.y - 5f;
                string name = string.IsNullOrEmpty(r.Name) ? "ROOM " + r.Id : r.Name.ToUpperInvariant();
                _canvas.Text(name, new Vector2(left + 14f, ty), 12f, NeonPalette.Bright, TextAlign.Left, 0.4f);
                _canvas.Text(r.Id, new Vector2(left + 440f, ty), 9f, NeonPalette.TextDim, TextAlign.Left, 0.1f);
                _canvas.Text((r.HostName ?? "").ToUpperInvariant(), new Vector2(left + 520f, ty), 11f, NeonPalette.Text, TextAlign.Left, 0.3f);
                _canvas.Text(ModeLabel(r.Robots, r.Teams) + (r.Drones > 0 ? $"  ·  {r.Drones} DRONES" : ""), new Vector2(left + 740f, ty), 9f, NeonPalette.Text, TextAlign.Left, 0.2f);
                _canvas.Text($"{r.Humans}/{r.Robots}" + (r.Watchers > 0 ? $"  ·  {r.Watchers} WATCHING" : ""), new Vector2(left + 960f, ty), 10f, NeonPalette.Text, TextAlign.Left, 0.2f);
                _canvas.Text(playing ? "PLAYING  ·  WATCH" : "WAITING  ·  JOIN", new Vector2(right - 14f, ty), 10f, c, TextAlign.Right, 0.4f);
                string id = r.Id;
                _netHits.Add((row, () => JoinRoom(id)));
                y -= rowH;
                shown++;
            }
            if (_welcomed && _lobbyRooms.Count == 0)
                _canvas.Text("NO ROOMS YET  ·  CREATE ONE AND OTHERS CAN JOIN", new Vector2(cx, top - 80f), 12f, NeonPalette.Text, TextAlign.Center, 0.4f);

            NetButton(new Rect(cx - 160f, 110f, 320f, 58f), "CREATE ROOM", NeonPalette.Bright, _welcomed, CreateRoom, true);
            NetButton(new Rect(40f, 40f, 180f, 40f), "SIGN OUT", NeonPalette.TextDim, true, SignOut, false, 10f);
            DrawServerBar(236f, true);
            _canvas.Text("CLICK A ROOM TO JOIN OR WATCH  ·  ESC TITLE MENU", new Vector2(w - 20f, 20f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
            DrawNetNote(w);
        }

        // ============================================================ room

        private void OnRoomState(RoomStateInfo r)
        {
            if (_screen == NetScreen.Title) return; // watching behind the title: only the match matters
            bool entering = _screen == NetScreen.Lobby;
            if (entering && !_expectRoom) return; // a late state from a room we've just left
            byte before = !entering && _room != null ? _room.State : (byte)0;
            _room = r;
            if (entering)
            {
                _screen = NetScreen.Room;
                _roomScreenOverMatch = false;
                _rejoinRoom = null;
                _expectRoom = false;
            }
            else if (_reconnecting) OnRejoined(r);
            OnRoomStateCoach(r, entering, before);
        }

        // ------------------------------------------------------------ rematch vote (multiplayer phase 6; designer 2026-12-16)

        /// <summary>A result is on show in a waiting room: seated players can vote to go again.</summary>
        private bool RematchOffered => _room != null && _room.State == 0
            && (_room.LastWinner != -2 || (_room.Series != null && _room.Series.Phase == SeriesPhase.Over));

        private void ToggleRematch()
        {
            int s = MySeat();
            if (s < 0 || !RematchOffered || _net == null) return;
            _net.Send(Codec.VoteRematch(!_room.Seats[s].Rematch));
        }

        /// <summary>The REMATCH button (seated players), the tally and the rule, under the result.</summary>
        private void DrawRematch(float cx, int mine, bool host)
        {
            int votes = 0, players = 0;
            foreach (SeatInfo s in _room.Seats)
            {
                if (!s.Taken) continue;
                players++;
                if (s.Rematch) votes++;
            }
            if (mine >= 0)
            {
                bool voted = _room.Seats[mine].Rematch;
                NetButton(new Rect(host ? cx + 20f : cx - 160f, 150f, 320f, 58f), voted ? "CANCEL REMATCH VOTE" : "REMATCH",
                    voted ? NeonPalette.TextDim : NeonPalette.Spark, true, ToggleRematch, !voted && !host);
            }
            if (players == 0) return;
            _canvas.Text($"REMATCH: {votes} OF {players} VOTE{(players == 1 ? "" : "S")}  ·  STARTS WHEN MOST PLAYERS VOTE", new Vector2(cx, 112f), 9f,
                votes > 0 ? NeonPalette.Spark : NeonPalette.TextDim, TextAlign.Center, votes > 0 ? 0.4f : 0.2f);
            _canvas.Text("PLAYERS WHO DON'T VOTE WATCH THE REMATCH  ·  AI BOTS TAKE THEIR SEATS", new Vector2(cx, 97f), 8f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
        }

        private int MySeat()
        {
            if (_room == null || _myUserId == null) return -1;
            for (int i = 0; i < _room.Seats.Length; i++) if (_room.Seats[i].UserId == _myUserId) return i;
            return -1;
        }

        private bool AmHost => _room != null && _myUserId != null && _room.HostUserId == _myUserId;

        private bool CanStart()
        {
            if (!AmHost || _room.State != 0) return false;
            bool anyone = false;
            foreach (SeatInfo s in _room.Seats)
            {
                if (!s.Taken) continue;
                anyone = true;
                if (!s.Ready) return false;
            }
            return anyone;
        }

        private void LeaveRoom()
        {
            if (_orderOpen) CloseOrderLine();
            if (_net != null && _net.Connected && _welcomed) _net.Send(Codec.Leave());
            _diffOpen = false;
            _room = null;
            _rejoinRoom = null;
            _rejoinSentAt = 0f;
            _expectRoom = false;
            _mirror = null;
            _match = null;
            _cfg = new ArenaConfig();
            _screen = NetScreen.Lobby;
            _lobbyNextList = 0f;
        }

        private void UpdateRoom()
        {
            PumpNet();
            if (_screen != NetScreen.Room) return;
            Keyboard k = Keyboard.current;
            bool reconnecting = KeepConnected(); // ArenaViewer.Net.cs
            if (_screen != NetScreen.Room) return;
            if (reconnecting)
            {
                // Reconnecting: the last picture stays up and a note can still be typed, but nothing is sent. Esc leaves.
                if (Online && !_roomScreenOverMatch) { _cfg = _match.Config; StepBackground(); }
                if (k != null && k.escapeKey.wasPressedThisFrame)
                {
                    if (_diffOpen) _diffOpen = false; else LeaveRoom();
                }
                return;
            }

            if (Online && !_roomScreenOverMatch)
            {
                _cfg = _match.Config;
                StepBackground();
                if (_match.IsOver && _orderOpen) CloseOrderLine();
                if (UpdateOnlineMatchKeys()) return;
                if (_match.IsOver)
                {
                    if (_roomMatchOverSince < 0f) _roomMatchOverSince = Time.unscaledTime;
                    bool enter = k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame);
                    // A series break starts its clock when the round ends, so its screen comes up right away (designer 2026-12-16).
                    bool inBreak = _room != null && _room.State == 2;
                    if (enter || inBreak || Time.unscaledTime - _roomMatchOverSince > 8f) ShowRoomScreen();
                }
                return;
            }

            if (_diffOpen) { UpdateDiff(); return; }
            if (_room != null && _room.State == 2) { UpdateBreak(k); if (_screen == NetScreen.Room && !_diffOpen) ClickNetHits(); return; }
            if (k != null)
            {
                if (k.escapeKey.wasPressedThisFrame) { LeaveRoom(); return; }
                if (_room != null) UpdateRevealKeys(k);
                if (_diffOpen) return;
                if (k.rKey.wasPressedThisFrame && MySeat() >= 0) ToggleReady();
                if (k.vKey.wasPressedThisFrame) ToggleRematch();
                if ((k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) && CanStart()) _net.Send(Codec.StartMatch());
            }
            ClickNetHits();
        }

        private void ShowRoomScreen()
        {
            if (_orderOpen) CloseOrderLine();
            _roomScreenOverMatch = true;
            _cfg = new ArenaConfig();
        }

        private void ToggleReady()
        {
            int s = MySeat();
            if (s < 0 || _room.State != 0) return;
            _net.Send(Codec.SetReady(!_room.Seats[s].Ready));
        }

        private void SendConfig(Action<RoomConfig> change)
        {
            if (!AmHost || _room.State != 0) return;
            RoomConfig c = _room.Config.Clone();
            change(c);
            _net.Send(Codec.UpdateConfig(c));
        }

        private void DrawRoom()
        {
            _netHits.Clear();
            float w = _cfg.ArenaWidth;
            float cx = w * 0.5f;
            if (_room == null) return;
            RoomConfig c = _room.Config;
            bool host = AmHost, waiting = _room.State == 0;
            int mine = MySeat();

            string title = string.IsNullOrEmpty(c.Name) ? "ROOM " + _room.Id : c.Name.ToUpperInvariant();
            _canvas.Text(title, new Vector2(cx, 830f), 28f, NeonPalette.Bright, TextAlign.Center, 1.1f);
            string hostName = "";
            foreach (SeatInfo s in _room.Seats) if (s.UserId == _room.HostUserId) hostName = s.Name;
            string sub = $"ROOM {_room.Id}" + (hostName.Length > 0 ? $"  ·  HOST {hostName.ToUpperInvariant()}" : host ? "  ·  YOU'RE THE HOST" : "")
                + (_room.Watchers > 0 ? $"  ·  {_room.Watchers} WATCHING" : "");
            _canvas.Text(sub, new Vector2(cx, 802f), 10f, NeonPalette.TextDim, TextAlign.Center, 0.2f);

            if (_room.State == 2)
            {
                // A series break: coaching instead of the rules and seats.
                DrawSeriesBreak(w, cx, mine);
                NetButton(new Rect(40f, 40f, 200f, 40f), "LEAVE ROOM", NeonPalette.TextDim, true, LeaveRoom, false, 10f);
                string keys = mine >= 0 ? "TYPE A NOTE  ·  ENTER SEND  ·  SHIFT+ENTER NEW LINE  ·  F4 CANCEL  ·  F5 READY  ·  TAB/F2 CHANGES  ·  ESC LEAVE"
                    : "TAB NEXT CHANGE  ·  F2 VIEW CODE  ·  ESC LEAVE";
                _canvas.Text(keys, new Vector2(w - 20f, 20f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
                DrawNetNote(w);
                return;
            }

            // The host's rules: a row of steppers (read-only for everyone else).
            float y = 740f;
            bool edit = host && waiting;
            string arena = c.Arena < 0 ? "RANDOM" : ArenaLayouts.All[c.Arena].Name.ToUpperInvariant();
            // Column widths by weight: MODE, ARENA, DRONES, RADAR, MOVING, STILL, BEST OF.
            float[] weights = { 1.25f, 1f, 0.6f, 1.25f, 1f, 1f, 0.6f };
            float unit = (w - 120f) / 6.7f, sx = 60f;
            Rect Col(int i) { float cw = unit * weights[i]; Rect rc = new Rect(sx, y, cw - 14f, 52f); sx += cw; return rc; }
            DrawStepper(Col(0), "MODE", ModeLabel(c.Robots, c.Teams), edit,
                d => SendConfig(x => { var m = Modes[Wrap(ModeOf(x) + d, 4)]; x.Robots = m.robots; x.Teams = m.teams; }));
            DrawStepper(Col(1), "ARENA", arena, edit,
                d => SendConfig(x => x.Arena = Wrap(x.Arena + 1 + d, ArenaLayouts.All.Count + 1) - 1));
            DrawStepper(Col(2), "DRONES", c.Drones == 0 ? "NONE" : c.Drones.ToString(), edit,
                d => SendConfig(x => x.Drones = Mathf.Clamp(x.Drones + d, 0, MaxDrones)));
            DrawStepper(Col(3), "RADAR", c.RadarThroughCover ? "SEES THROUGH COVER" : "BLOCKED BY COVER", edit,
                d => SendConfig(x => x.RadarThroughCover = !x.RadarThroughCover));
            DrawStepper(Col(4), "RADAR RANGE MOVING", $"{c.RadarMoving:0.00}×", edit,
                d => SendConfig(x => x.RadarMoving = Mathf.Clamp(Mathf.Round((x.RadarMoving + d * SliderStep) / SliderStep) * SliderStep, MovingMin, MovingMax)));
            DrawStepper(Col(5), "RADAR RANGE STILL", $"{c.RadarStill:0.00}×", edit,
                d => SendConfig(x => x.RadarStill = Mathf.Clamp(Mathf.Round((x.RadarStill + d * SliderStep) / SliderStep) * SliderStep, StillMin, StillMax)));
            DrawStepper(Col(6), "BEST OF", Math.Max(1, c.BestOf).ToString(), edit,
                d => SendConfig(x =>
                {
                    int[] bo = OnlineCoaching.BestOfChoices;
                    x.BestOf = bo[Wrap(Math.Max(0, Array.IndexOf(bo, x.BestOf)) + d, bo.Length)];
                }));
            SeriesInfo series = _room.Series ?? new SeriesInfo();
            if (series.BestOf > 1 && (series.Phase == SeriesPhase.Playing || (!waiting && series.Round > 0)))
                _canvas.Text($"BEST OF {series.BestOf}  ·  ROUND {series.Round}  ·  {WinsText(series)}", new Vector2(cx, 703f), 10f, NeonPalette.Spark, TextAlign.Center, 0.4f);

            // Seats.
            int n = _room.Seats.Length;
            float gap = 20f, cardW = Mathf.Min(340f, (w - 120f - gap * (n - 1)) / n);
            float total = cardW * n + gap * (n - 1);
            float x0 = cx - total * 0.5f;
            for (int i = 0; i < n; i++) DrawSeatCard(i, new Rect(x0 + i * (cardW + gap), 330f, cardW, 350f), mine, waiting);

            // Result of the last match, then the start, rematch and leave buttons.
            bool rematch = RematchOffered, voteButton = rematch && mine >= 0;
            if (waiting && series.BestOf > 1 && series.Phase == SeriesPhase.Over) DrawSeriesOver(cx);
            else if (_room.LastWinner != -2 && waiting)
            {
                string res = _room.LastWinner < 0 ? "LAST MATCH: DRAW" : $"LAST MATCH: {(_room.LastWinnerName ?? "").ToUpperInvariant()} {(c.Teams ? "WIN" : "WINS")}";
                _canvas.Text(res + "  ·  " + (_room.LastReason ?? "").ToUpperInvariant(), new Vector2(cx, 306f), 10f, NeonPalette.Text, TextAlign.Center, 0.3f);
                DrawOrderReveal(cx, 288f);
            }
            if (!waiting)
            {
                _canvas.Text(_mirror != null && _mirror.HasState ? "MATCH IN PROGRESS" : "MATCH STARTING", new Vector2(cx, 200f), 14f, NeonPalette.Energy, TextAlign.Center, 0.6f);
                if (Online) NetButton(new Rect(cx - 140f, 120f, 280f, 54f), "WATCH THE MATCH", NeonPalette.Energy, true, () => _roomScreenOverMatch = false);
            }
            else if (host)
            {
                // With a rematch vote on offer the host's START sits beside the REMATCH button.
                float sx0 = voteButton ? cx - 340f : cx - 160f;
                bool can = CanStart();
                NetButton(new Rect(sx0, 150f, 320f, 58f), "START MATCH", NeonPalette.Bright, can, () => _net.Send(Codec.StartMatch()), can);
                string why = can ? "ENTER START" : mine < 0 && !AnyoneSeated() ? "SOMEONE NEEDS TO TAKE A SEAT" : "WAITING FOR EVERYONE SEATED TO BE READY";
                _canvas.Text(why, new Vector2(sx0 + 160f, 130f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
            }
            else if (voteButton)
            {
                _canvas.Text("OR THE HOST STARTS WHEN EVERYONE SEATED IS READY", new Vector2(cx, 132f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
            }
            else
            {
                _canvas.Text(mine >= 0 ? "THE HOST STARTS WHEN EVERYONE SEATED IS READY" : "YOU'RE WATCHING  ·  TAKE AN EMPTY SEAT TO PLAY", new Vector2(cx, 180f), 11f, NeonPalette.Text, TextAlign.Center, 0.3f);
            }
            if (rematch) DrawRematch(cx, mine, host);
            NetButton(new Rect(40f, 40f, 200f, 40f), "LEAVE ROOM", NeonPalette.TextDim, true, LeaveRoom, false, 10f);
            _canvas.Text("EMPTY SEATS ARE PLAYED BY RANDOM SAMPLE BOTS  ·  R READY" + (voteButton ? "  ·  V REMATCH" : "") + "  ·  ESC LEAVE", new Vector2(w - 20f, 20f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
            DrawNetNote(w);
        }

        private bool AnyoneSeated()
        {
            foreach (SeatInfo s in _room.Seats) if (s.Taken) return true;
            return false;
        }

        private void DrawStepper(Rect r, string label, string value, bool editable, Action<int> change)
        {
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.5f));
            _canvas.Rect(r.min, r.max, 1.2f, NeonPalette.WithAlpha(NeonPalette.Border, 0.7f), 0.3f);
            _canvas.Text(label, new Vector2(r.center.x, r.yMax - 15f), 7.5f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
            _canvas.Text(value, new Vector2(r.center.x, r.yMin + 12f), 10.5f, editable ? NeonPalette.Bright : NeonPalette.Text, TextAlign.Center, 0.4f);
            if (!editable) return;
            Rect lt = new Rect(r.xMin, r.yMin, 34f, r.height), rt = new Rect(r.xMax - 34f, r.yMin, 34f, r.height);
            _canvas.Text("<", new Vector2(lt.center.x, lt.center.y - 7f), 14f, NeonPalette.Bright, TextAlign.Center, 0.6f);
            _canvas.Text(">", new Vector2(rt.center.x, rt.center.y - 7f), 14f, NeonPalette.Bright, TextAlign.Center, 0.6f);
            _netHits.Add((lt, () => change(-1)));
            _netHits.Add((rt, () => change(1)));
        }

        private void DrawSeatCard(int i, Rect r, int mine, bool waiting)
        {
            SeatInfo s = _room.Seats[i];
            RoomConfig c = _room.Config;
            Color team = NeonPalette.Teams[i];
            bool isMine = i == mine;
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(team, isMine ? 0.08f : 0.03f));
            _canvas.Rect(r.min, r.max, isMine ? 2.4f : 1.4f, NeonPalette.WithAlpha(team, isMine ? 1f : 0.6f), isMine ? 1f : 0.4f);
            string head = $"SEAT {i + 1}" + (c.Teams ? (i % 2 == 0 ? "  ·  TEAM 1" : "  ·  TEAM 2") : "");
            _canvas.Text(head, new Vector2(r.center.x, r.yMax - 24f), 9f, team, TextAlign.Center, 0.3f);

            float cy = r.yMax - 80f;
            if (s.Taken)
            {
                _canvas.Text(s.Name.ToUpperInvariant(), new Vector2(r.center.x, cy), 18f, NeonPalette.Bright, TextAlign.Center, 0.8f);
                string tags = (s.UserId == _room.HostUserId ? "HOST" : "") + (isMine ? (s.UserId == _room.HostUserId ? "  ·  YOU" : "YOU") : "");
                if (tags.Length > 0) _canvas.Text(tags, new Vector2(r.center.x, cy - 24f), 8f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
                string bot = SeatBotLabel(s);
                string status = !s.Connected ? "DISCONNECTED" : s.Ready ? "READY" : "NOT READY";
                Color sc = !s.Connected ? NeonPalette.Amber : s.Ready ? NeonPalette.Energy : NeonPalette.TextDim;
                if (isMine && waiting)
                {
                    // Your bot and, under it, your ability (designer 2026-12-16; only you see it until the match starts).
                    DrawStepper(new Rect(r.xMin + 16f, cy - 96f, r.width - 32f, 44f), "YOUR BOT", _uploadPending != null ? "UPLOADING..." : bot, true, CycleBot);
                    AbilityType mineAb = s.Ability;
                    _myAbility = mineAb;
                    DrawStepper(new Rect(r.xMin + 16f, cy - 148f, r.width - 32f, 44f), "YOUR ABILITY  ·  ONLY YOU SEE IT",
                        mineAb == AbilityType.None ? "NONE" : AbilityLongName(mineAb), true, SendAbilityPick);
                    if (s.Rematch && RematchOffered) status += "  ·  VOTED REMATCH";
                    _canvas.Text(status, new Vector2(r.center.x, r.yMin + 110f), 11f, sc, TextAlign.Center, 0.6f);
                }
                else
                {
                    _canvas.Text("BOT  " + bot, new Vector2(r.center.x, cy - 80f), 10f, NeonPalette.Text, TextAlign.Center, 0.3f);
                    _canvas.Text(status, new Vector2(r.center.x, r.yMin + 120f), 13f, sc, TextAlign.Center, 0.6f);
                    if (s.Rematch && RematchOffered) _canvas.Text("VOTED REMATCH", new Vector2(r.center.x, r.yMin + 144f), 9f, NeonPalette.Spark, TextAlign.Center, 0.5f);
                }
                if (isMine && waiting)
                {
                    NetButton(new Rect(r.xMin + 16f, r.yMin + 60f, r.width - 32f, 44f), s.Ready ? "NOT READY" : "READY", s.Ready ? NeonPalette.TextDim : NeonPalette.Energy, true, ToggleReady, !s.Ready, 12f);
                    NetButton(new Rect(r.xMin + 16f, r.yMin + 14f, r.width - 32f, 36f), "LEAVE SEAT", NeonPalette.TextDim, true, () => _net.Send(Codec.LeaveSeat()), false, 9f);
                }
            }
            else
            {
                _canvas.Text("AI FILL-IN", new Vector2(r.center.x, cy), 16f, NeonPalette.Text, TextAlign.Center, 0.4f);
                _canvas.Text(string.IsNullOrEmpty(s.BotName) ? "RANDOM SAMPLE BOT" : s.BotName.ToUpperInvariant(), new Vector2(r.center.x, cy - 24f), 8f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
                if (waiting && _myUserId != null)
                {
                    int seat = i;
                    NetButton(new Rect(r.xMin + 16f, r.yMin + 40f, r.width - 32f, 50f), mine >= 0 ? "MOVE HERE" : "TAKE SEAT", team, true, () => _net.Send(Codec.TakeSeat(seat)), mine < 0, 12f);
                }
            }
        }
    }
}
