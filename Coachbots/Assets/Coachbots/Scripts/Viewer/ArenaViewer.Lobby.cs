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
            _menuOpen = _optionsOpen = _keyFocus = false;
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
                if (UpdateKeyFocus(k)) return;
                bool enter = !_keyFocus && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame);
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
            ScreenIcon(Icon.Globe);

            float y = 620f;
            if (_providersTask == null || !_providersTask.IsCompleted)
                DrawSpinner(new Vector2(cx, y), NeonPalette.Text);
            else if (_providersTask.Status != TaskStatus.RanToCompletion)
            {
                _canvas.Text("CAN'T REACH " + ServerLabel, new Vector2(cx, y + 20f), 14f, NeonPalette.Amber, TextAlign.Center, 0.6f);
                NetButton(new Rect(cx - 250f, y - 80f, 240f, 54f), "TRY AGAIN", NeonPalette.Bright, true, () => OpenSignIn(""), true, 13f, Icon.Retry, "THE SERVER MAY JUST BE OFF RIGHT NOW");
                NetButton(new Rect(cx + 10f, y - 80f, 240f, 54f), "SERVER", NeonPalette.Amber, true, OpenServerEdit, false, 13f, Icon.Server, "ANOTHER ADDRESS. ASK YOUR HOST FOR IT");
            }
            else
            {
                bool any = false;
                bool waiting = _signInTask != null;
                foreach (string p in Providers)
                {
                    if (p == "dev") continue;
                    any = true;
                    string label = p.ToUpperInvariant();
                    Color c = p == "google" ? NeonPalette.Bright : p == "discord" ? new Color(0.50f, 0.56f, 1f) : NeonPalette.Teams[1];
                    string provider = p;
                    NetButton(new Rect(cx - 200f, y - 25f, 400f, 54f), label, c, !waiting, () => BrowserSignIn(provider), false, 15f, p == "google" ? Icon.Google : p == "discord" ? Icon.Discord : Icon.Person, "SIGN IN IN YOUR BROWSER. ONLY PLAYING NEEDS IT, WATCHING DOESN'T");
                    y -= 80f;
                }
                if (DevSignInOffered)
                {
                    y -= 10f;
                    Rect box = new Rect(cx - 200f, y - 40f, 250f, 46f);
                    _canvas.FillRect(box.min, box.max, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.8f));
                    _canvas.Rect(box.min, box.max, 1.4f, NeonPalette.WithAlpha(NeonPalette.Amber, 0.8f), 0.4f);
                    bool caret = !waiting && (int)(Time.unscaledTime * 2f) % 2 == 0;
                    _canvas.Text(_devName + (caret ? "_" : ""), new Vector2(box.xMin + 12f, box.center.y - 6f), 13f, NeonPalette.Bright, TextAlign.Left, 0.4f);
                    Tip(box, "A TEST SERVER: TYPE ANY NAME");
                    NetButton(new Rect(cx + 60f, y - 40f, 140f, 46f), null, NeonPalette.Amber, !waiting, DevSignIn, false, 12f, Icon.Check, "SIGN IN  ·  ENTER");
                    y -= 70f;
                    any = true;
                }
                if (!any) _canvas.Text("SIGN-IN ISN'T SET UP ON THIS SERVER YET", new Vector2(cx, y), 12f, NeonPalette.Amber, TextAlign.Center, 0.4f);
                if (waiting)
                    IconText(Icon.Globe, "FINISH IN YOUR BROWSER", new Vector2(cx, y - 20f), 12f, NeonPalette.Energy);
            }
            if (_signInMsg.Length > 0) _canvas.Text(_signInMsg, new Vector2(cx, 200f), 11f, NeonPalette.Amber, TextAlign.Center, 0.4f);
            DrawServerBar(w - 76f, _signInTask == null);
            BackButton(_netHits, "BACK  ·  ESC", EnterTitle);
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
                if (UpdateKeyFocus(k)) return;
                if (!_keyFocus && k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)) { GoLobby(_sessionToken); return; }
                ClickNetHits();
                return;
            }
            KeepConnected(); // ArenaViewer.Net.cs
            if (_screen != NetScreen.Lobby) return;
            if (_welcomed && Time.unscaledTime > _lobbyNextList) { _net.Send(Codec.ListRooms()); _lobbyNextList = Time.unscaledTime + 2f; }
            if (k != null && k.escapeKey.wasPressedThisFrame) { EnterTitle(); return; }
            UpdateLobbyScroll(k);
            if (UpdateKeyFocus(k)) return;
            if (!_keyFocus && k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)) { CreateRoom(); return; }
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
            ScreenIcon(Icon.Globe);
            if (_lobbyUnreachable)
            {
                _canvas.Text("CAN'T REACH " + ServerLabel, new Vector2(cx, 640f), 14f, NeonPalette.Amber, TextAlign.Center, 0.6f);
                NetButton(new Rect(cx - 250f, 540f, 240f, 54f), "TRY AGAIN", NeonPalette.Bright, true, () => GoLobby(_sessionToken), true, 13f, Icon.Retry, "THE SERVER MAY JUST BE OFF RIGHT NOW  ·  ENTER");
                NetButton(new Rect(cx + 10f, 540f, 240f, 54f), "SERVER", NeonPalette.Amber, true, OpenServerEdit, false, 13f, Icon.Server, "ANOTHER ADDRESS. ASK YOUR HOST FOR IT");
                DrawLobbyCorners(w);
                DrawNetNote(w);
                return;
            }
            if (_net != null && _net.Closed) _canvas.Text((_net.Failure ?? "disconnected").ToUpperInvariant(), new Vector2(cx, 780f), 10f, NeonPalette.Amber, TextAlign.Center, 0.3f);
            else if (!_welcomed && !_reconnecting) DrawSpinner(new Vector2(cx, 786f), NeonPalette.Text);

            // A room per row: its name, the kind of match, drones, players, watchers, and whether a click plays or watches.
            float left = 140f, right = w - 140f, top = 770f, rowH = 52f;
            float y = top - 16f;
            for (int i = _lobbyFirst; i < _lobbyRooms.Count && i < _lobbyFirst + LobbyRows; i++)
            {
                RoomInfo r = _lobbyRooms[i];
                Rect row = new Rect(left, y - rowH, right - left, rowH - 6f);
                bool playing = r.State == 1;
                Color c = playing ? NeonPalette.Energy : NeonPalette.Text;
                _canvas.FillRect(row.min, row.max, NeonPalette.WithAlpha(c, 0.05f));
                _canvas.Rect(row.min, row.max, 1.2f, NeonPalette.WithAlpha(c, 0.5f), 0.3f);
                string name = string.IsNullOrEmpty(r.Name) ? "ROOM " + r.Id : r.Name.ToUpperInvariant();
                float my = row.center.y;
                _canvas.Text(Fit(name, 13f, 560f), new Vector2(left + 18f, my - StrokeFont.Size(13f) * 0.5f), 13f, NeonPalette.Bright, TextAlign.Left, 0.4f);
                DrawModeIcons(new Vector2(left + 720f, my), r.Robots, r.Teams, 10f, 0.9f);
                if (r.Drones > 0) IconText(Icon.Drone, r.Drones.ToString(), new Vector2(left + 860f, my), 12f, NeonPalette.Drone, TextAlign.Left);
                IconText(Icon.Person, $"{r.Humans}/{r.Robots}", new Vector2(left + 980f, my), 12f, NeonPalette.Text, TextAlign.Left);
                if (r.Watchers > 0) IconText(Icon.Eye, r.Watchers.ToString(), new Vector2(left + 1110f, my), 12f, NeonPalette.TextDim, TextAlign.Left);
                DrawIcon(playing ? Icon.Eye : Icon.Play, new Vector2(right - 36f, my), 12f, c, 0.7f);
                Tip(row, $"{(playing ? "A MATCH IS ON: WATCH IT" : "WAITING TO START: JOIN")}\nHOST {r.HostName}  ·  {ModeLabel(r.Robots, r.Teams)}{(r.Drones > 0 ? $"  ·  {r.Drones} DRONE{(r.Drones == 1 ? "" : "S")}" : "")}");
                string id = r.Id;
                _netHits.Add((row, () => JoinRoom(id)));
                y -= rowH;
            }
            DrawLobbyPager(cx);
            if (_welcomed && _lobbyRooms.Count == 0)
                _canvas.Text("NO ROOMS YET", new Vector2(cx, top - 120f), 13f, NeonPalette.Text, TextAlign.Center, 0.4f);

            NetButton(new Rect(cx - 160f, 100f, 320f, 62f), "NEW ROOM", NeonPalette.Bright, _welcomed, CreateRoom, true, 14f, Icon.Plus, "YOURS, FOR OTHERS TO JOIN  ·  ENTER");
            DrawLobbyCorners(w);
            DrawNetNote(w);
        }

        private void DrawLobbyCorners(float w)
        {
            NetButton(new Rect(w - 76f, _cfg.ArenaHeight - 60f, 56f, 42f), null, NeonPalette.Text, true, SignOut, false, 13f, Icon.Leave, _welcomed ? $"SIGNED IN AS {(_myName ?? "").ToUpperInvariant()}. CLICK TO SIGN OUT" : "SIGN OUT");
            DrawServerBar(w - 142f, true);
            BackButton(_netHits, "TITLE MENU  ·  ESC", EnterTitle);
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
                NetButton(new Rect(host ? cx + 10f : cx - 160f, 140f, 320f, 62f), $"REMATCH  {votes}/{players}", voted ? NeonPalette.Energy : NeonPalette.Spark, true, ToggleRematch, !voted && !host, 14f, Icon.Retry,
                    (voted ? "YOU VOTED. CLICK TO TAKE IT BACK  ·  V" : "VOTE TO GO AGAIN  ·  V") + "\nIT STARTS WHEN MOST PLAYERS VOTE. THOSE WHO DON'T WATCH, AND THE COMPUTER TAKES THEIR SEATS");
                return;
            }
            if (players > 0) Tip(IconText(Icon.Retry, $"{votes}/{players}", new Vector2(cx, 118f), 13f, votes > 0 ? NeonPalette.Spark : NeonPalette.TextDim), "VOTES FOR A REMATCH. IT STARTS WHEN MOST PLAYERS VOTE");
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
            _menuOpen = _optionsOpen = _keyFocus = false;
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
                // Reconnecting: the last picture stays up and a note can still be typed, but nothing is sent. Esc: the menu.
                if (Online && !_roomScreenOverMatch) { _cfg = _match.Config; StepBackground(); }
                if (_menuOpen) UpdateMenu();
                else if (k != null && k.escapeKey.wasPressedThisFrame)
                {
                    if (_diffOpen) _diffOpen = false; else OpenMenu();
                }
                return;
            }

            if (Online && !_roomScreenOverMatch)
            {
                _cfg = _match.Config;
                StepBackground();
                if (_match.IsOver && _orderOpen) CloseOrderLine();
                if (_menuOpen) UpdateMenu(); else UpdateOnlineMatchKeys();
                if (_screen != NetScreen.Room || _match == null) return; // left from the menu
                if (_match.IsOver)
                {
                    if (_roomMatchOverSince < 0f) _roomMatchOverSince = Time.unscaledTime;
                    bool enter = !_menuOpen && k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame);
                    // A series break starts its clock when the round ends, so its screen comes up right away (designer 2026-12-16).
                    bool inBreak = _room != null && _room.State == 2;
                    if (enter || inBreak || Time.unscaledTime - _roomMatchOverSince > 8f) ShowRoomScreen();
                }
                return;
            }

            if (_menuOpen) { UpdateMenu(); return; }
            if (_diffOpen) { UpdateDiff(); return; }
            if (_room != null && _room.State == 2) { UpdateBreak(k); if (_screen == NetScreen.Room && !_diffOpen) ClickNetHits(); return; }
            if (k != null)
            {
                if (k.escapeKey.wasPressedThisFrame) { OpenMenu(); return; }
                if (_room != null) UpdateRevealKeys(k);
                if (_diffOpen) return;
                // Tab belongs to the code changes while the last round's are on show.
                if (UpdateKeyFocus(k, _lastReveal == null || _room == null || _room.Series.Phase != SeriesPhase.Over)) return;
                if (k.rKey.wasPressedThisFrame && MySeat() >= 0) ToggleReady();
                if (k.vKey.wasPressedThisFrame) ToggleRematch();
                if (!_keyFocus && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) && CanStart()) _net.Send(Codec.StartMatch());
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
            Tip(new Rect(cx - 300f, 820f, 600f, 46f), $"ROOM {_room.Id}" + (hostName.Length > 0 ? $"  ·  HOST {hostName}" : ""));
            if (_room.Watchers > 0) Tip(IconText(Icon.Eye, _room.Watchers.ToString(), new Vector2(96f, 861f), 12f, NeonPalette.Text, TextAlign.Left), _room.Watchers == 1 ? "1 PERSON WATCHING" : $"{_room.Watchers} PEOPLE WATCHING");

            if (_room.State == 2)
            {
                // A series break: coaching instead of the rules and seats.
                DrawSeriesBreak(w, cx, mine);
                BackButton(_netHits, "LEAVE THE ROOM", LeaveRoom, Icon.Leave);
                DrawNetNote(w);
                return;
            }

            // The host's rules: a row of steppers (read-only for everyone else).
            float y = 740f;
            bool edit = host && waiting;
            string arena = c.Arena < 0 ? "?" : ArenaLayouts.All[c.Arena].Name.ToUpperInvariant();
            // Column widths by weight: mode, arena, drones, radar through cover, moving, still, best of.
            float[] weights = { 1.3f, 1.25f, 0.7f, 0.7f, 0.95f, 0.95f, 0.75f };
            float unit = (w - 120f) / 6.6f, sx = 60f;
            Rect Col(int i) { float cw = unit * weights[i]; Rect rc = new Rect(sx, y, cw - 14f, 46f); sx += cw; return rc; }
            DrawStepper(Col(0), Icon.None, "", ModeLabel(c.Robots, c.Teams), edit,
                d => SendConfig(x => { var m = Modes[Wrap(ModeOf(x) + d, 4)]; x.Robots = m.robots; x.Teams = m.teams; }), at => DrawModeIcons(at, c.Robots, c.Teams, 10f));
            DrawStepper(Col(1), Icon.Arena, arena, c.Arena < 0 ? "A RANDOM ARENA" : "THE ARENA", edit,
                d => SendConfig(x => x.Arena = Wrap(x.Arena + 1 + d, ArenaLayouts.All.Count + 1) - 1));
            DrawStepper(Col(2), Icon.Drone, c.Drones.ToString(), "HOSTILE DRONES", edit,
                d => SendConfig(x => x.Drones = Mathf.Clamp(x.Drones + d, 0, MaxDrones)));
            DrawStepper(Col(3), c.RadarThroughCover ? Icon.SeeThrough : Icon.SeeBlocked, "", c.RadarThroughCover ? "RADAR SEES THROUGH COVER" : "COVER BLOCKS RADAR", edit,
                d => SendConfig(x => x.RadarThroughCover = !x.RadarThroughCover));
            DrawStepper(Col(4), Icon.RadarMoving, $"{c.RadarMoving * 100f:0}%", "RADAR RANGE WHILE DRIVING", edit,
                d => SendConfig(x => x.RadarMoving = Mathf.Clamp(Mathf.Round((x.RadarMoving + d * SliderStep) / SliderStep) * SliderStep, MovingMin, MovingMax)));
            DrawStepper(Col(5), Icon.RadarStill, $"{c.RadarStill * 100f:0}%", "RADAR RANGE STANDING STILL", edit,
                d => SendConfig(x => x.RadarStill = Mathf.Clamp(Mathf.Round((x.RadarStill + d * SliderStep) / SliderStep) * SliderStep, StillMin, StillMax)));
            DrawStepper(Col(6), Icon.Trophy, Math.Max(1, c.BestOf).ToString(), c.BestOf > 1 ? $"BEST OF {c.BestOf}, WITH A COACHING BREAK BETWEEN ROUNDS" : "A SINGLE MATCH", edit,
                d => SendConfig(x =>
                {
                    int[] bo = OnlineCoaching.BestOfChoices;
                    x.BestOf = bo[Wrap(Math.Max(0, Array.IndexOf(bo, x.BestOf)) + d, bo.Length)];
                }));
            SeriesInfo series = _room.Series ?? new SeriesInfo();
            if (series.BestOf > 1 && (series.Phase == SeriesPhase.Playing || (!waiting && series.Round > 0)))
                Tip(IconText(Icon.Trophy, WinsText(series), new Vector2(cx, 710f), 12f, NeonPalette.Spark), $"ROUND {series.Round}, BEST OF {series.BestOf}");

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
                Tip(IconText(Icon.Trophy, _room.LastWinner < 0 ? "DRAW" : (_room.LastWinnerName ?? "").ToUpperInvariant(), new Vector2(cx, 304f), 12f, _room.LastWinner < 0 ? NeonPalette.Text : c.Teams ? NeonPalette.Teams[_room.LastWinner % 2] : SideColor(_room.LastWinner), TextAlign.Center, 0.5f),
                    $"THE LAST MATCH\n{_room.LastReason}");
                DrawOrderReveal(cx, 272f);
            }
            if (!waiting)
            {
                if (Online) NetButton(new Rect(cx - 160f, 140f, 320f, 62f), "WATCH", NeonPalette.Energy, true, () => _roomScreenOverMatch = false, false, 14f, Icon.Eye, "A MATCH IS ON");
                else DrawSpinner(new Vector2(cx, 170f), NeonPalette.Energy);
            }
            else if (host)
            {
                // With a rematch vote on offer the host's START sits beside the REMATCH button.
                float sx0 = voteButton ? cx - 330f : cx - 160f;
                bool can = CanStart();
                string why = can ? "ENTER" : mine < 0 && !AnyoneSeated() ? "SOMEONE NEEDS TO TAKE A SEAT FIRST" : "ONCE EVERYONE SEATED IS READY";
                NetButton(new Rect(sx0, 140f, 320f, 62f), "START", NeonPalette.Bright, can, () => _net.Send(Codec.StartMatch()), can, 14f, Icon.Play, why);
            }
            else if (!voteButton)
            {
                if (mine < 0)
                {
                    DrawIcon(Icon.Eye, new Vector2(cx, 186f), 18f, NeonPalette.TextDim, 0.3f);
                    Tip(new Rect(cx - 30f, 160f, 60f, 52f), "YOU'RE WATCHING. TAKE AN EMPTY SEAT TO PLAY");
                }
                else if (_room.Seats[mine].Ready) _canvas.Text("WAITING FOR THE HOST", new Vector2(cx, 180f), 11f, NeonPalette.Text, TextAlign.Center, 0.3f);
            }
            if (rematch) DrawRematch(cx, mine, host);
            BackButton(_netHits, "LEAVE THE ROOM", LeaveRoom, Icon.Leave);
            DrawNetNote(w);
        }

        private bool AnyoneSeated()
        {
            foreach (SeatInfo s in _room.Seats) if (s.Taken) return true;
            return false;
        }

        /// <summary>One choice: its picture and value, with arrows either side for whoever may change it.</summary>
        private void DrawStepper(Rect r, Icon icon, string value, string tip, bool editable, Action<int> change, Action<Vector2> picture = null)
        {
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.5f));
            _canvas.Rect(r.min, r.max, 1.2f, NeonPalette.WithAlpha(NeonPalette.Border, 0.7f), 0.3f);
            if (picture != null) picture(r.center);
            else if (value.Length == 0) DrawIcon(icon, r.center, 14f, editable ? NeonPalette.Bright : NeonPalette.Text, 0.4f);
            else IconText(icon, Fit(value, 11f, r.width - 106f), r.center, 11f, editable ? NeonPalette.Bright : NeonPalette.Text);
            Tip(r, tip);
            if (!editable) return;
            Rect lt = new Rect(r.xMin, r.yMin, 34f, r.height), rt = new Rect(r.xMax - 34f, r.yMin, 34f, r.height);
            DrawIcon(Icon.Left, lt.center, 7f, NeonPalette.Bright, 0.5f);
            DrawIcon(Icon.Right, rt.center, 7f, NeonPalette.Bright, 0.5f);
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
            SeatHead(i, s, new Vector2(r.center.x, r.yMax - 34f), 14f);

            float cy = r.yMax - 80f;
            if (s.Taken)
            {
                _canvas.Text(s.Name.ToUpperInvariant(), new Vector2(r.center.x, cy), 18f, NeonPalette.Bright, TextAlign.Center, 0.8f);
                string bot = SeatBotLabel(s);
                bool voted = s.Rematch && RematchOffered;
                if (isMine && waiting)
                {
                    // Your bot and, under it, your ability (designer 2026-12-16; only you see it until the match starts).
                    _myAbility = s.Ability;
                    DrawStepper(new Rect(r.xMin + 16f, cy - 72f, r.width - 32f, 46f), Icon.Robot, _uploadPending != null ? "UPLOADING" : bot, "YOUR BOT", true, CycleBot);
                    DrawStepper(new Rect(r.xMin + 16f, cy - 126f, r.width - 32f, 46f), AbilityIcon(s.Ability), "",
                        (s.Ability == AbilityType.None ? "NO ABILITY" : $"{AbilityLongName(s.Ability)}: {AbilityBlurb(s.Ability)}") + "\nONLY YOU SEE YOUR PICK", true, SendAbilityPick);
                    NetButton(new Rect(r.xMin + 16f, r.yMin + 62f, r.width - 32f, 48f), "READY", s.Ready ? NeonPalette.Energy : NeonPalette.Text, true, ToggleReady, !s.Ready, 13f, Icon.Check, s.Ready ? "CLICK TO TAKE IT BACK  ·  R" : "R");
                    NetButton(new Rect(r.xMin + 16f, r.yMin + 14f, r.width - 32f, 40f), null, NeonPalette.TextDim, true, () => _net.Send(Codec.LeaveSeat()), false, 9f, Icon.Leave, "LEAVE THE SEAT");
                }
                else
                {
                    IconText(Icon.Robot, Fit(bot, 11f, r.width - 60f), new Vector2(r.center.x, cy - 60f), 11f, NeonPalette.Text);
                    var at = new Vector2(r.center.x, r.yMin + 90f);
                    SeatState(s, at, 20f);
                    if (voted) DrawIcon(Icon.Retry, at + new Vector2(56f, 0f), 12f, NeonPalette.Spark, 0.6f);
                    Tip(r, (!s.Connected ? "DISCONNECTED" : s.Ready ? "READY" : "NOT READY") + (voted ? "  ·  VOTED FOR A REMATCH" : ""));
                }
            }
            else
            {
                _canvas.Text(string.IsNullOrEmpty(s.BotName) ? "?" : Fit(s.BotName.ToUpperInvariant(), 13f, r.width - 24f), new Vector2(r.center.x, cy), 13f, NeonPalette.Text, TextAlign.Center, 0.4f);
                Tip(r, string.IsNullOrEmpty(s.BotName) ? "THE COMPUTER PLAYS THIS SEAT, WITH A RANDOM BOT" : "THE COMPUTER PLAYS THIS SEAT");
                if (waiting && _myUserId != null)
                {
                    int seat = i;
                    NetButton(new Rect(r.xMin + 16f, r.yMin + 40f, r.width - 32f, 54f), "SIT HERE", team, true, () => _net.Send(Codec.TakeSeat(seat)), mine < 0, 13f, Icon.Person);
                }
            }
        }
    }
}
