using System;
using System.Collections.Generic;
using System.IO;
using Coachbots.Net;
using Coachbots.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// The title menu and the connection to the game server. Behind the title a live room plays when the server has one
    /// (watched without signing in), otherwise sample bots fight locally (designer 2026-12-16). Server matches are watched
    /// through a mirror match fed by the server's frames, so everything that draws a local match draws them unchanged.
    /// Sign-in, the lobby and room screens are in ArenaViewer.Lobby.cs.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        [Header("Multiplayer")]
        [Tooltip("The game server's WebSocket address.")]
        [SerializeField] private string serverUrl = "ws://127.0.0.1:5280/ws";

        private enum NetScreen { None, Title, SignIn, Lobby, Room }
        private NetScreen _screen = NetScreen.None;

        private NetClient _net;
        private MatchMirror _mirror;
        private PlaybackClock _playClock;
        /// <summary>Who the server says we are (null until welcomed, or when only watching).</summary>
        private string _myUserId, _myName;
        private bool _welcomed;
        private string _netNote = "";
        private float _netNoteUntil;
        private readonly List<(Rect rect, Action action)> _netHits = new List<(Rect, Action)>();

        // Title: what plays behind the menu.
        private int _titleFocus;
        private string _titleLiveRoom;      // room being watched behind the title, if any
        private string _titleLiveLabel = "";
        private float _titleNextList, _titleRetryAt, _titleWatchSince, _titleOverSince = -1f;
        private readonly System.Random _titleRng = new System.Random();

        /// <summary>True while a server match is on screen inside a room.</summary>
        private bool Online => _screen == NetScreen.Room && _match != null && _mirror != null && _match == _mirror.Match;

        // ============================================================ title

        private void EnterTitle()
        {
            StopOnline();
            CloseSignIn();
            _screen = NetScreen.Title;
            _inSetup = false;
            _paused = false;
            _titleFocus = 0;
            _titleLiveRoom = null;
            StartDemo();
            Connect(null);
            _titleRetryAt = Time.unscaledTime + 10f;
        }

        /// <summary>Sample bots fighting locally behind the title: random robots, arena and mode.</summary>
        private void StartDemo()
        {
            _mirror = null;
            int robots = 2 + _titleRng.Next(3);
            var room = new RoomConfig { Robots = robots, Teams = robots == 4 && _titleRng.Next(2) == 0, Drones = _titleRng.Next(3) };
            var bots = new string[robots];
            for (int i = 0; i < robots; i++) bots[i] = MatchSetup.RandomSample(_titleRng);
            MatchSettings s = MatchSetup.FromRoom(room, bots, _titleRng);
            _cfg = MatchSetup.Config(s);
            _match = MatchSetup.Build(s);
            _titleLiveLabel = "";
            _titleOverSince = -1f;
            ResetMatchVisuals();
        }

        private void UpdateTitle()
        {
            float now = Time.unscaledTime;
            PumpNet();
            if (_net == null || _net.Closed)
            {
                if (_titleLiveRoom != null) { _titleLiveRoom = null; StartDemo(); }
                if (now > _titleRetryAt) { Connect(null); _titleRetryAt = now + 10f; }
            }
            else if (_welcomed)
            {
                if (_titleLiveRoom == null && now > _titleNextList) { _net.Send(Codec.ListRooms()); _titleNextList = now + 5f; }
                // A room we asked to watch that never started a match: try another.
                if (_titleLiveRoom != null && _mirror == null && now - _titleWatchSince > 4f) LeaveTitleRoom();
            }

            StepBackground();
            if (_match != null && _match.IsOver)
            {
                if (_titleOverSince < 0f) _titleOverSince = now;
                if (now - _titleOverSince > 5f)
                {
                    if (_titleLiveRoom != null) LeaveTitleRoom();
                    StartDemo();
                    if (_welcomed) { _net.Send(Codec.ListRooms()); _titleNextList = now + 5f; }
                }
            }

            Keyboard k = Keyboard.current;
            if (k != null)
            {
                if (k.upArrowKey.wasPressedThisFrame || k.downArrowKey.wasPressedThisFrame || k.tabKey.wasPressedThisFrame) _titleFocus = 1 - _titleFocus;
                if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) { if (_titleFocus == 0) PlayLocal(); else PlayOnline(); return; }
                if (k.lKey.wasPressedThisFrame) { PlayLocal(); return; }
                if (k.oKey.wasPressedThisFrame) { PlayOnline(); return; }
            }
            ClickNetHits();
        }

        private void LeaveTitleRoom()
        {
            if (_net != null && _net.Connected) _net.Send(Codec.Leave());
            _titleLiveRoom = null;
            _titleNextList = Time.unscaledTime + 5f;
            if (_mirror != null && _match == _mirror.Match) StartDemo();
            _mirror = null;
        }

        private void PlayLocal()
        {
            StopOnline();
            _screen = NetScreen.None;
            _match = null;
            _cfg = new ArenaConfig();
            EnterSetup();
        }

        /// <summary>Advances whatever match is on screen: a mirror at match speed behind the newest frame, or a local match.</summary>
        private void StepBackground()
        {
            if (_match == null) return;
            if (_mirror != null && _match == _mirror.Match)
            {
                int n = _playClock.TicksToAdvance(Time.deltaTime * NetSpeed, _cfg.Dt, _mirror.Buffered, _mirror.EndReceived);
                for (int i = 0; i < n && _mirror.Advance(); i++) AfterStep();
            }
            else if (!_match.IsOver)
            {
                _accumulator += Time.deltaTime;
                int steps = 0;
                while (_accumulator >= _cfg.Dt && steps < 64 && !_match.IsOver) { _match.Step(); AfterStep(); _accumulator -= _cfg.Dt; steps++; }
            }
            float simDt = _match.IsOver ? Time.deltaTime : Now - _lastParticleTime;
            _lastParticleTime = Now;
            if (simDt > 0f) { EmitContinuous(simDt); _particles.Update(simDt); }
        }

        private void DrawTitle()
        {
            float w = _cfg.ArenaWidth, h = _cfg.ArenaHeight;
            if (_match != null)
            {
                _canvas.Fade = 0.32f;
                DrawMatchScene();
                _canvas.Fade = 1f;
            }
            _netHits.Clear();
            Vector2 c = new Vector2(w * 0.5f, h * 0.5f);
            _canvas.FillRect(c + new Vector2(-300f, -150f), c + new Vector2(300f, 190f), NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.75f));
            _canvas.Rect(c + new Vector2(-300f, -150f), c + new Vector2(300f, 190f), 2f, NeonPalette.WithAlpha(NeonPalette.Border, 0.9f), 1f);
            _canvas.Text("COACHBOTS", c + new Vector2(0f, 110f), 52f, NeonPalette.Bright, TextAlign.Center, 1.6f, 0.15f);
            _canvas.Text("COACH THE AI THAT CODES YOUR ROBOT", c + new Vector2(0f, 76f), 10f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
            NetButton(new Rect(c.x - 160f, c.y - 10f, 320f, 58f), "PLAY LOCAL", NeonPalette.Teams[0], true, PlayLocal, _titleFocus == 0);
            NetButton(new Rect(c.x - 160f, c.y - 90f, 320f, 58f), "PLAY ONLINE", NeonPalette.Teams[1], true, PlayOnline, _titleFocus == 1);
            _canvas.Text("UP/DOWN CHOOSE  ·  ENTER  ·  L LOCAL  ·  O ONLINE", c + new Vector2(0f, -130f), 8f, NeonPalette.TextDim, TextAlign.Center, 0.1f);

            string live = _titleLiveLabel.Length > 0 ? "LIVE  ·  " + _titleLiveLabel : "DEMO  ·  SAMPLE BOTS";
            _canvas.Text(live, new Vector2(w - 16f, 18f), 9f, _titleLiveLabel.Length > 0 ? NeonPalette.Energy : NeonPalette.TextDim, TextAlign.Right, 0.3f);
            DrawNetNote(w);
        }

        // ============================================================ connection

        /// <summary>Opens a fresh connection: with a session token to play, or none to just list and watch rooms.</summary>
        private void Connect(string token)
        {
            StopOnline();
            _net = new NetClient(serverUrl, token);
            _welcomed = false;
            _myUserId = null; _myName = null;
            _playClock = new PlaybackClock();
        }

        private void StopOnline()
        {
            _reconnecting = false;
            _reconnectAt = 0f;
            _rejoinSentAt = 0f;
            if (_net == null) return;
            if (_net.Connected) _net.Send(Codec.Leave());
            _net.Dispose();
            _net = null;
            _mirror = null;
            _welcomed = false;
        }

        /// <summary>Handles every message waiting from the server.</summary>
        private void PumpNet()
        {
            while (_net != null && _net.TryReceive(out byte[] msg))
            {
                switch (Codec.TypeOf(msg))
                {
                    case MsgType.Welcome:
                    {
                        Codec.WelcomeInfo wi = Codec.ReadWelcome(Codec.Body(msg));
                        _welcomed = true;
                        _myUserId = wi.SignedIn ? wi.UserId : null;
                        _myName = wi.SignedIn ? wi.Name : null;
                        OnWelcome(wi.SignedIn);
                        break;
                    }
                    case MsgType.RoomList: OnRoomList(Codec.ReadRoomList(Codec.Body(msg))); break;
                    case MsgType.RoomState: OnRoomState(Codec.ReadRoomState(Codec.Body(msg))); break;
                    case MsgType.MatchStart:
                        _mirror = new MatchMirror(Codec.ReadMatchStart(Codec.Body(msg)));
                        _playClock = new PlaybackClock();
                        ResetOnlineOrders();
                        break;
                    case MsgType.OrderReply: OnOnlineOrderReply(Codec.ReadOrderReply(Codec.Body(msg))); break;
                    case MsgType.PlayerStatus: OnPlayerStatus(Codec.ReadPlayerStatus(Codec.Body(msg))); break;
                    case MsgType.SlowMoState: _slowMo = Codec.ReadSlowMoState(Codec.Body(msg)); break;
                    case MsgType.MatchOrders:
                        _lastMatchOrders = Codec.ReadMatchOrders(Codec.Body(msg));
                        if (_screen == NetScreen.Lobby) _earlyOrders = true;
                        break;
                    case MsgType.Frame:
                        if (_mirror == null) break;
                        bool first = !_mirror.HasState;
                        _mirror.Push(Codec.ReadFrame(Codec.Body(msg)));
                        if (first && _mirror.HasState) OnMirrorReady();
                        break;
                    case MsgType.MatchEnd:
                        _mirror?.PushEnd(Codec.ReadMatchEnd(Codec.Body(msg)));
                        break;
                    case MsgType.BotList: OnBotList(Codec.ReadBotList(Codec.Body(msg))); break;
                    case MsgType.UploadReply: OnUploadReply(Codec.ReadUploadReply(Codec.Body(msg))); break;
                    case MsgType.CoachStatus: OnCoachStatus(Codec.ReadCoachStatus(Codec.Body(msg))); break;
                    case MsgType.RoundReveal: OnRoundReveal(Codec.ReadRoundReveal(Codec.Body(msg))); break;
                    case MsgType.BotCode: OnBotCode(Codec.ReadBotCode(Codec.Body(msg))); break;
                    case MsgType.Error:
                    {
                        string text = Codec.ReadString(Codec.Body(msg)) ?? "";
                        // The room we were in closed while we were away.
                        if (_reconnecting && _rejoinSentAt > 0f && text.StartsWith("no room", StringComparison.OrdinalIgnoreCase)) RoomGone();
                        else ShowNetNote(text);
                        break;
                    }
                }
            }
        }

        /// <summary>The mirror has its first frame: put it on screen.</summary>
        private void OnMirrorReady()
        {
            _match = _mirror.Match;
            _cfg = _match.Config;
            _titleOverSince = -1f;
            _roomMatchOverSince = -1f;
            _roomScreenOverMatch = false;
            if (_screen == NetScreen.Room) _diffOpen = false; // a code-changes view left open closes when the next round starts
            ResetMatchVisuals();
            if (_screen == NetScreen.Title)
            {
                var names = new List<string>();
                foreach (Robot r in _match.Robots) names.Add(r.Name.ToUpperInvariant());
                _titleLiveLabel = $"ROOM {_mirror.Start.RoomId}  ·  {string.Join(" VS ", names)}";
            }
        }

        private void OnWelcome(bool signedIn)
        {
            if (_screen == NetScreen.Title) { _net.Send(Codec.ListRooms()); _titleNextList = Time.unscaledTime + 5f; return; }
            if (_screen == NetScreen.Lobby || _screen == NetScreen.Room)
            {
                if (!signedIn)
                {
                    // The saved session ran out or was signed out elsewhere.
                    SaveSession(null, null);
                    OpenSignIn("YOUR SESSION EXPIRED  ·  PLEASE SIGN IN AGAIN");
                    return;
                }
                _everWelcomed = true;
                _net.Send(Codec.ListRooms());
                _net.Send(Codec.ListBots());
                if (_reconnecting)
                {
                    // Back on the server: ask for our room again (a seat is kept through a match or series), or we're done.
                    if (_screen == NetScreen.Room && _rejoinRoom != null)
                    {
                        _net.Send(Codec.Watch(_rejoinRoom));
                        _rejoinSentAt = Time.unscaledTime;
                    }
                    else FinishReconnect();
                }
            }
        }

        // ============================================================ automatic reconnect

        /// <summary>
        /// Automatic reconnect (multiplayer phase 6; designer 2026-12-16). When the connection drops in the lobby or a room
        /// the game retries after 1, 2, 4, then every 8 s for up to two minutes, signs in again with the session token and
        /// asks for the room it was in. The screen, the last picture of a match and a note being typed all stay as they are.
        /// </summary>
        private const float ReconnectGiveUpSeconds = 120f;
        private const float ReconnectMaxWait = 8f;
        private const float RejoinAnswerSeconds = 6f;
        private bool _reconnecting, _everWelcomed;
        private int _reconnectAttempt;
        private float _reconnectSince, _rejoinSentAt;

        /// <summary>
        /// Keeps the connection up while in the lobby or a room. Returns true while it is reconnecting (the caller holds
        /// everything that would talk to the server); the screen may have changed when it returns.
        /// </summary>
        private bool KeepConnected()
        {
            float now = Time.unscaledTime;
            if (_reconnecting && now - _reconnectSince > ReconnectGiveUpSeconds)
            {
                EnterTitle();
                ShowNetNote("LOST THE CONNECTION TO THE SERVER  ·  CHOOSE PLAY ONLINE TO TRY AGAIN");
                return true;
            }
            if (_net != null && !_net.Closed)
            {
                // Connected again but the room never answered: treat it as gone.
                if (_reconnecting && _welcomed && _rejoinSentAt > 0f && now - _rejoinSentAt > RejoinAnswerSeconds) RoomGone();
                return _reconnecting;
            }
            if (!_reconnecting) BeginReconnect();
            if (_reconnectAt <= 0f) _reconnectAt = now + Mathf.Min(ReconnectMaxWait, Mathf.Pow(2f, _reconnectAttempt));
            if (now < _reconnectAt) return true;
            _reconnectAt = 0f;
            _reconnectAttempt++;
            // A fresh connection that leaves the picture, the room and who we are in place.
            _net?.Dispose();
            _net = new NetClient(serverUrl, _sessionToken);
            _welcomed = false;
            return true;
        }

        /// <summary>The connection just dropped: forget what belonged to it, keep what the player sees and is typing.</summary>
        private void BeginReconnect()
        {
            _reconnecting = true;
            _reconnectSince = Time.unscaledTime;
            _reconnectAttempt = 0;
            _reconnectAt = 0f;
            _rejoinSentAt = 0f;
            _welcomed = false;
            _rejoinRoom = _screen == NetScreen.Room && _room != null ? _room.Id : null;
            if (_orderOpen) CloseOrderLine();
            _iHoldSlowMo = false;
            _onlineOrderPending = false;
            _slowMo = new SlowMoInfo();
            ForgetCoachRequests();
        }

        private void FinishReconnect()
        {
            _reconnecting = false;
            _reconnectAt = 0f;
            _rejoinSentAt = 0f;
            _rejoinRoom = null;
            ShowNetNote("RECONNECTED");
        }

        /// <summary>We're back on the server but the room isn't there any more.</summary>
        private void RoomGone()
        {
            FinishReconnect();
            LeaveRoom();
            ShowNetNote("THAT ROOM HAS CLOSED  ·  BACK TO THE ROOM LIST");
        }

        /// <summary>The first room state after reconnecting: we're back in the room.</summary>
        private void OnRejoined(RoomStateInfo r)
        {
            FinishReconnect();
            // The match we were watching ended while we were away: its frozen picture has nothing more coming.
            if (r.State != 1 && _mirror != null && _match == _mirror.Match && !_mirror.EndReceived)
            {
                _mirror = null;
                _match = null;
                _cfg = new ArenaConfig();
                _roomScreenOverMatch = false;
            }
        }

        private void DrawReconnectBanner()
        {
            if (!_reconnecting || (_screen != NetScreen.Lobby && _screen != NetScreen.Room)) return;
            float w = _cfg.ArenaWidth, h = _cfg.ArenaHeight;
            Vector2 c = new Vector2(w * 0.5f, h - 62f);
            _canvas.FillRect(c + new Vector2(-330f, -34f), c + new Vector2(330f, 34f), NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.92f));
            _canvas.Rect(c + new Vector2(-330f, -34f), c + new Vector2(330f, 34f), 2f, NeonPalette.WithAlpha(NeonPalette.Amber, 0.9f), 0.8f);
            _canvas.Text(_everWelcomed ? "RECONNECTING..." : "CONNECTING...", c + new Vector2(0f, 2f), 18f, NeonPalette.Amber, TextAlign.Center, 0.9f);
            int elapsed = Mathf.FloorToInt(Time.unscaledTime - _reconnectSince);
            string detail = (_reconnectAttempt > 0 ? $"ATTEMPT {_reconnectAttempt}  ·  " : "") + $"{elapsed} S OF {ReconnectGiveUpSeconds:0}  ·  ESC {(_screen == NetScreen.Room ? "LEAVE" : "TITLE MENU")}";
            _canvas.Text(detail, c + new Vector2(0f, -24f), 8f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
        }

        private void OnRoomList(List<RoomInfo> rooms)
        {
            if (_screen == NetScreen.Lobby) { _lobbyRooms = rooms; return; }
            if (_screen != NetScreen.Title || _titleLiveRoom != null) return;
            var playing = rooms.FindAll(r => r.State == 1);
            if (playing.Count == 0) return;
            RoomInfo pick = playing[_titleRng.Next(playing.Count)];
            _titleLiveRoom = pick.Id;
            _titleWatchSince = Time.unscaledTime;
            _mirror = null;
            _net.Send(Codec.Watch(pick.Id));
        }

        private void ShowNetNote(string text)
        {
            _netNote = text.ToUpperInvariant();
            _netNoteUntil = Time.unscaledTime + 5f;
        }

        private void DrawNetNote(float w)
        {
            if (_netNote.Length == 0 || Time.unscaledTime > _netNoteUntil) return;
            _canvas.Text(_netNote, new Vector2(w * 0.5f, 60f), 10f, NeonPalette.Amber, TextAlign.Center, 0.4f);
        }

        /// <summary>Connection status line in the match HUD while watching a room's match.</summary>
        private void DrawOnlineStatus(float w)
        {
            if (!Online) return;
            string s = $"ROOM {_mirror.Start.RoomId}  ·  ON THE SERVER{OnlineSeriesTag}";
            if (_net == null || _net.Closed) s = (_net?.Failure ?? "disconnected").ToUpperInvariant() + "  ·  ESC BACK";
            _canvas.Text(s, new Vector2(12f, _cfg.ArenaHeight + TopStripHeight - 14f), 8f, _net == null || _net.Closed ? NeonPalette.Amber : NeonPalette.TextDim, TextAlign.Left, 0.1f);
        }

        // ============================================================ screens: shared plumbing

        private void UpdateNetScreen()
        {
            switch (_screen)
            {
                case NetScreen.Title: UpdateTitle(); break;
                case NetScreen.SignIn: UpdateSignIn(); break;
                case NetScreen.Lobby: UpdateLobby(); break;
                case NetScreen.Room: UpdateRoom(); break;
            }
        }

        private void DrawNetScreen()
        {
            switch (_screen)
            {
                case NetScreen.Title: DrawTitle(); break;
                case NetScreen.SignIn: DrawGrid(); DrawSignIn(); break;
                case NetScreen.Lobby: DrawGrid(); DrawLobby(); break;
                case NetScreen.Room:
                    if (Online && !_roomScreenOverMatch) { DrawMatchScene(); DrawHud(); DrawOrders(); }
                    else if (_diffOpen) DrawDiff();
                    else { DrawGrid(); DrawRoom(); }
                    break;
            }
            DrawReconnectBanner();
        }

        private void DrawGrid()
        {
            float w = _cfg.ArenaWidth, h = _cfg.ArenaHeight;
            for (float x = 100f; x < w; x += 100f) _canvas.Line(new Vector2(x, 0f), new Vector2(x, h), 1f, NeonPalette.GridMinor, 0f);
            for (float y = 100f; y < h; y += 100f) _canvas.Line(new Vector2(0f, y), new Vector2(w, y), 1f, NeonPalette.GridMinor, 0f);
            _canvas.Rect(Vector2.zero, new Vector2(w, h), 2.5f, NeonPalette.Border, 1f);
        }

        private void NetButton(Rect r, string label, Color c, bool enabled, Action action, bool focused = false, float textSize = 13f)
        {
            if (!enabled) c = NeonPalette.Dead;
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(c, focused ? 0.14f : 0.05f));
            _canvas.Rect(r.min, r.max, focused ? 2.4f : 1.5f, NeonPalette.WithAlpha(c, focused ? 1f : 0.75f), focused ? 1.1f : 0.5f);
            _canvas.Text(label, new Vector2(r.center.x, r.center.y - textSize * 0.45f), textSize, c, TextAlign.Center, focused ? 0.9f : 0.5f);
            if (enabled) _netHits.Add((r, action));
        }

        private void ClickNetHits()
        {
            Mouse m = Mouse.current;
            if (m == null || !m.leftButton.wasPressedThisFrame) return;
            Vector2 at = _cam.ScreenToWorldPoint(m.position.ReadValue());
            foreach ((Rect rect, Action action) in _netHits.ToArray())
            {
                if (!rect.Contains(at)) continue;
                action();
                return;
            }
        }

        // ============================================================ saved session

        /// <summary>
        /// The session token lives in the project's Library folder in the editor and in the player's data folder in builds,
        /// never in Assets (that is in the repo). Multiplayer Play Mode's extra players share the main editor's Library, so
        /// each gets its own file from the -name it's launched with ("Player 2" ...) and signs in as someone different.
        /// </summary>
        private static string SessionFile => Application.isEditor
            ? Path.Combine(Application.dataPath, "..", "Library", "CoachbotsSession" + EditorPlayerSuffix + ".txt")
            : Path.Combine(Application.persistentDataPath, "session.txt");

        /// <summary>"" in the main editor; "-Player2" and so on in a Multiplayer Play Mode player.</summary>
        private static string EditorPlayerSuffix
        {
            get
            {
                string[] args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, "-name");
                if (i < 0 || i + 1 >= args.Length) return "";
                var sb = new System.Text.StringBuilder("-");
                foreach (char ch in args[i + 1]) if (char.IsLetterOrDigit(ch)) sb.Append(ch);
                return sb.Length > 1 ? sb.ToString() : "";
            }
        }

        private static (string token, string name) LoadSession()
        {
            try
            {
                if (!File.Exists(SessionFile)) return (null, null);
                string[] lines = File.ReadAllLines(SessionFile);
                return lines.Length >= 1 && lines[0].Length > 0 ? (lines[0], lines.Length > 1 ? lines[1] : "") : (null, null);
            }
            catch (Exception) { return (null, null); }
        }

        private static void SaveSession(string token, string name)
        {
            try
            {
                if (token == null) { if (File.Exists(SessionFile)) File.Delete(SessionFile); return; }
                File.WriteAllLines(SessionFile, new[] { token, name ?? "" });
            }
            catch (Exception e) { Debug.LogWarning("Couldn't save the sign-in session: " + e.Message); }
        }
    }
}
