using Coachbots.Net;
using Coachbots.Punch;
using Coachbots.PunchWire;
using Coachbots.Viewer;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// Punch! online (phase 8): coach against another person, or watch. The server plays the fight and reads both
    /// coaches' words; this game replays it from the plans the server sends (PunchMirror), so the view is the same as
    /// single-player's, seen from your own corner (or the red one when watching). Both corners are heard by everyone:
    /// your fighter answers in its voice; the other corner's words and answers come across the ring.
    /// </summary>
    public sealed partial class PunchViewer
    {
        private PunchOnline _online;
        private int _onlineFight, _lobbyPick, _onlineRound;
        private bool _onlineTitle, _watching;
        private PunchRoomPhase _onlinePhase;

        private bool Online => _online != null && _screen == Screen.Fight && _online.Mirror != null && _match == _online.Mirror.Match;

        /// <summary>The menu's ONLINE: the lobby, on the server Punch! was opened with, with the arena's sign-in.</summary>
        private void OpenOnline()
        {
            if (string.IsNullOrEmpty(PunchLaunch.Token)) { Note("SIGN IN FROM THE ARENA'S PLAY ONLINE FIRST, THEN OPEN PUNCH! AGAIN"); return; }
            if (_online == null)
            {
                string server = string.IsNullOrEmpty(PunchLaunch.ServerBase) ? "http://localhost:5280" : PunchLaunch.ServerBase;
                _online = new PunchOnline(server, PunchLaunch.Token, ShareVoicePref);
            }
            _screen = Screen.Lobby;
        }

        private void CloseOnline()
        {
            _online?.Dispose();
            _online = null;
            if (_screen != Screen.Menu) ToMenu();
        }


        /// <summary>Every frame: the server's news, a fight that just started, and corner lines to show and speak.</summary>
        private void UpdateOnline()
        {
            if (_online == null) return;
            _online.Update(Time.unscaledTime);
            if (_online.Note != null && Time.unscaledTime - _online.NoteAt < 0.1f) Note(_online.Note.ToUpperInvariant());
            if (_online.Mirror != null && _online.FightNumber != _onlineFight && _online.Fighting)
            {
                _onlineFight = _online.FightNumber;
                StartOnlineFight();
            }
            if (!Online) { _online.Corner.Clear(); return; }
            while (_online.Corner.Count > 0) CornerHeard(_online.Corner.Dequeue());
        }

        /// <summary>The server rang the room's START: into the fight, from our own corner.</summary>
        private void StartOnlineFight()
        {
            PunchMirror m = _online.Mirror;
            int seat = _online.MySeat;
            _watching = seat < 0;
            _me = _watching ? 0 : seat;
            _match = m.Match;
            _seed = m.Start.Seed;
            _title = m.Start.Title;
            _career = false;
            _cpu = null;
            _opponent = PunchStyle.Standard;
            _opponent.Name = m.Start.Names[1 - _me];
            _opponent.Scouting = m.Start.Owners[1 - _me] == null ? "The computer's corner. It shouts its plan." : "Another coach's fighter. Listen to their corner: you hear every word.";
            _firstBark = default;
            _scene.Player = _me;
            _plan = 0; _heard = null; _rivalBark = ""; _endHandled = false; _preFightLeft = 0f; _breakSkipped = false;
            _rigs = new[] { new WireRig(0), new WireRig(1) };
            _scene.People = new WireCrowd(_seed, LastName(m.Start.Names[0]), LastName(m.Start.Names[1]));
            ResetCrowdSound(); _scene.CrowdShot = 0f;
            _commentary = new PunchCommentary(_seed);
            _commentaryUntil = 0f; _showReport = false; _reportRows = null;
            _inCorner = false; _scene.Corner = false; _cornerNote = null; _talk.Clear(); _shown.Clear(); _sayQueue.Clear();
            _accumulator = 0f; _eventsSeen = 0; _excitement = 0.2f; _breakLeft = 0f; _introLeft = IntroSeconds; _cardFlash = 0f; _roundBanner = 0f;
            _onlinePhase = m.Clock.Phase; _onlineRound = 1; _speed = 1f; _paused = false;
            _screen = Screen.Fight;
            ListenFightStarted(); // phase 11: the one-time notice, fresh captions
        }

        /// <summary>Online, the fight moves with the server: a few ticks a frame toward its clock, a little faster when behind.</summary>
        private void AdvanceOnline(float dt)
        {
            PunchMirror m = _online.Mirror;
            PunchClockInfo c = m.Clock;
            if (_introLeft > 0f) _introLeft -= dt; // the intro plays over the start of the pre-fight talk
            _roundBanner = Mathf.Max(0f, _roundBanner - dt);
            float bell = _online.BellIn(Time.unscaledTime);
            _preFightLeft = c.Phase == PunchRoomPhase.PreFight && _introLeft <= 0f ? Mathf.Max(0.01f, bell) : 0f;
            _breakLeft = c.Phase == PunchRoomPhase.Break ? bell : 0f;

            // The bells: the first one, and each new round.
            bool rang = (_onlinePhase == PunchRoomPhase.PreFight && c.Phase == PunchRoomPhase.Fighting) || c.Round > _onlineRound;
            _onlinePhase = c.Phase;
            if (rang)
            {
                _onlineRound = c.Round;
                if (_introLeft > 0f) _introLeft = 0f;
                _roundBanner = 1.6f;
                RingBell();
            }

            if (_match.IsOver) return;
            float tick = _match.Config.Dt;
            _accumulator += dt;
            int want = (int)(_accumulator / tick);
            int behind = m.Behind;
            if (behind > _match.Config.TickRate / 4) want += behind / 8; // catch up gently
            int steps = m.Advance(Mathf.Min(want, 240));
            _accumulator = Mathf.Min(_accumulator - steps * tick, tick); // never bank time the server hasn't played yet
            if (_accumulator < 0f) _accumulator = 0f;
        }

        /// <summary>A line from either corner. Ours: the fighter answers in its voice. Theirs: across the ring.</summary>
        private void CornerHeard(PunchCornerInfo c)
        {
            ListenCaption(c); // phase 11: captions for watchers listening in
            bool ours = c.Fighter == _me;
            string reply = c.Reply != PunchCornerInfo.NoReply ? PunchVoice.ReplyText((PunchReply)c.Reply) : null;
            if (ours)
            {
                if (c.Words.Length > 0)
                {
                    if (_watching) _heard = c.Words.ToUpperInvariant();
                    if (c.Between && _inCorner) { var t = new CornerTurn { Coach = true, Text = c.Words }; _talk.Add(t); _shown.Add(t); }
                }
                if (c.Computer && c.Say.Length > 0) { Note(c.Say.ToUpperInvariant()); return; }
                if (c.Say.Length > 0)
                {
                    _aiThinking = false;
                    AudioClip clip = Render(c.Phonemes, c.Say.GetHashCode());
                    if (clip == null) _clips.TryGetValue(PunchReply.GotIt, out clip);
                    _talk.Add(new CornerTurn { Coach = false, Text = c.Say });
                    if (_inCorner) _sayQueue.Enqueue((c.Say, clip));
                }
                else if (reply != null)
                {
                    _aiThinking = false;
                    if (c.Between && _inCorner)
                    {
                        _clips.TryGetValue((PunchReply)c.Reply, out AudioClip clip);
                        _talk.Add(new CornerTurn { Coach = false, Text = reply });
                        _sayQueue.Enqueue((reply, clip));
                    }
                    else Reply((PunchReply)c.Reply);
                }
                return;
            }
            // Their corner: the coach's words as said, then the fighter's answer (or the computer's bark), in the thinner voice.
            if (c.Say.Length > 0) RivalBark(new CornerLine { Text = c.Say, Phonemes = c.Phonemes });
            else if (c.Words.Length > 0) { _rivalBark = c.Words.ToUpperInvariant(); _rivalBarkUntil = Time.unscaledTime + 3.5f; }
            else if (reply != null) { _rivalBark = reply.ToUpperInvariant(); _rivalBarkUntil = Time.unscaledTime + 2.5f; }
        }

        /// <summary>Online, words go to the server (it reads them as single-player does, and everyone hears them).</summary>
        private void ShoutOnline(string words)
        {
            if (_watching) { Note("YOU'RE WATCHING: TAKE A CORNER BEFORE THE NEXT FIGHT TO COACH"); return; }
            if (!InBreak)
            {
                float cd = PunchReport.CooldownLeft(_match, _me);
                if (cd > 0f) { Note($"HE CAN'T TAKE MORE YET · {cd:0.0} S"); return; }
            }
            _online.Say(words);
            _aiThinking = true;
        }

        // ------------------------------------------------------------ lobby

        private void LobbyKeys(Keyboard k)
        {
            if (_online == null) { _screen = Screen.Menu; return; }
            RoomStateInfo room = _online.Room;
            bool enter = k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame;
            if (room == null)
            {
                int n = _online.Rooms.Count;
                if (n > 0)
                {
                    if (k.upArrowKey.wasPressedThisFrame || k.wKey.wasPressedThisFrame) _lobbyPick = (_lobbyPick + n - 1) % n;
                    if (k.downArrowKey.wasPressedThisFrame || k.sKey.wasPressedThisFrame) _lobbyPick = (_lobbyPick + 1) % n;
                    _lobbyPick = Mathf.Clamp(_lobbyPick, 0, n - 1);
                    if (enter) _online.Join(_online.Rooms[_lobbyPick].Id);
                }
                if (k.tKey.wasPressedThisFrame) _onlineTitle = !_onlineTitle;
                if (k.nKey.wasPressedThisFrame) _online.CreateRoom(_onlineTitle);
                if (k.escapeKey.wasPressedThisFrame) CloseOnline();
                return;
            }
            if (_online.Mirror != null && enter && (_online.Fighting || _online.Mirror.Match.IsOver) && _match == _online.Mirror.Match) { _screen = Screen.Fight; return; } // back to the fight
            if (k.digit1Key.wasPressedThisFrame) _online.TakeSeat(0);
            if (k.digit2Key.wasPressedThisFrame) _online.TakeSeat(1);
            if (k.lKey.wasPressedThisFrame) _online.LeaveSeat();
            if (k.rKey.wasPressedThisFrame && _online.MySeat >= 0) _online.SetReady(!_online.MeReady);
            if (k.tKey.wasPressedThisFrame && _online.IsHost && !_online.Fighting) _online.SetTitle(!room.Config.Title);
            if (enter && _online.IsHost && !_online.Fighting) _online.Start();
            if (k.escapeKey.wasPressedThisFrame) _online.LeaveRoom();
        }

        private void DrawLobby()
        {
            float halfW = HalfW;
            _canvas.FillRect(new Vector2(-halfW, -540f), new Vector2(halfW, 540f), NeonPalette.WithAlpha(NeonPalette.Background.linear, 0.7f));
            _canvas.Text("PUNCH!  ONLINE", new Vector2(0f, 380f), 56f, NeonPalette.Amber, TextAlign.Center, 1.2f);
            if (_online == null) return;
            string fail = _online.Failure;
            if (fail != null || !_online.Welcomed)
            {
                string why = fail == null ? "CONNECTING..." : ((_online.Welcomed ? "LOST THE SERVER: " : "CAN'T REACH THE SERVER: ") + fail).ToUpperInvariant();
                _canvas.Text(why, new Vector2(0f, 0f), 14f, fail != null ? NeonPalette.Red : NeonPalette.Text, TextAlign.Center, 0.3f);
                Button(Box(0f, -440f, 200f, 40f), "BACK", NeonPalette.Bright, CloseOnline);
                return;
            }

            RoomStateInfo room = _online.Room;
            Vector2 min = new Vector2(-620f, -330f), max = new Vector2(620f, 300f);
            Panel(min, max);
            if (room == null)
            {
                _canvas.Text("FIGHTS", new Vector2(min.x + 28f, max.y - 40f), 20f, NeonPalette.Bright, TextAlign.Left, 0.4f);
                if (_online.Rooms.Count == 0) _canvas.Text("NO FIGHTS RIGHT NOW. MAKE ONE BELOW.", new Vector2(0f, 0f), 14f, NeonPalette.Text, TextAlign.Center, 0.2f);
                float y = max.y - 100f;
                for (int i = 0; i < _online.Rooms.Count && i < 9; i++)
                {
                    RoomInfo r = _online.Rooms[i];
                    Rect row = new Rect(min.x + 20f, y - 18f, max.x - min.x - 40f, 44f);
                    if (Hover(row)) _lobbyPick = i;
                    bool on = i == _lobbyPick;
                    if (on) _canvas.FillRect(row.min, row.max, NeonPalette.WithAlpha(NeonPalette.Amber, 0.1f));
                    Color col = on ? NeonPalette.Amber : NeonPalette.Bright;
                    _canvas.Text(r.Name, new Vector2(min.x + 40f, y), 16f, col, TextAlign.Left, on ? 0.6f : 0.2f);
                    _canvas.Text($"{r.Humans}/2 CORNERS  ·  {r.Watchers}/{PunchRoomRules.MaxWatchers} WATCHING  ·  {(r.State == 1 ? "FIGHTING" : "WAITING")}", new Vector2(max.x - 40f, y), 11f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
                    string id = r.Id;
                    HitArea(row, () => _online.Join(id));
                    y -= 52f;
                }
                ButtonRow(0f, -400f, 42f, 14f,
                    ("NEW FIGHT", NeonPalette.Amber, (System.Action)(() => _online.CreateRoom(_onlineTitle)), 200f),
                    (_onlineTitle ? "TITLE FIGHT · 5 ROUNDS" : "3 ROUNDS", NeonPalette.Bright, (System.Action)(() => _onlineTitle = !_onlineTitle), 240f),
                    ("BACK", NeonPalette.Bright, (System.Action)CloseOnline, 140f));
                DrawVoiceShareButton(-442f);
                DrawLobbyHint("CLICK A FIGHT TO JOIN IT  ·  KEYS WORK TOO: ARROWS, ENTER, N, T, ESC");
                return;
            }

            _canvas.Text(room.Config.Title ? "TITLE FIGHT  ·  5 ROUNDS" : "3 ROUNDS", new Vector2(0f, max.y - 40f), 14f, NeonPalette.Amber, TextAlign.Center, 0.3f);
            int mine = _online.MySeat;
            bool waiting = !_online.Fighting;
            for (int i = 0; i < 2; i++)
            {
                SeatInfo s = room.Seats.Length > i ? room.Seats[i] : new SeatInfo();
                float x = i == 0 ? -300f : 300f;
                Color team = NeonPalette.Teams[i];
                Rect corner = Box(x, 100f, 460f, 200f);
                bool canTake = waiting && !s.Taken;
                if (canTake && Hover(corner)) _canvas.FillRect(corner.min, corner.max, NeonPalette.WithAlpha(team, 0.1f));
                _canvas.Rect(corner.min, corner.max, 1.5f, NeonPalette.WithAlpha(team, 0.5f), 0.3f);
                _canvas.Text(i == 0 ? "RED CORNER" : "BLUE CORNER", new Vector2(x, 160f), 13f, team, TextAlign.Center, 0.3f);
                _canvas.Text(s.Taken ? s.Name.ToUpperInvariant() : "THE COMPUTER", new Vector2(x, 100f), 26f, s.Taken ? NeonPalette.Bright : NeonPalette.TextDim, TextAlign.Center, 0.6f);
                if (s.Taken) _canvas.Text(s.Ready ? "READY" : s.Connected ? "NOT READY" : "AWAY", new Vector2(x, 60f), 12f, s.Ready ? NeonPalette.Teams[0] : NeonPalette.TextDim, TextAlign.Center, 0.2f);
                if (s.Taken && s.UserId == _online.MyUserId) _canvas.Text("YOU", new Vector2(x, 30f), 10f, NeonPalette.Amber, TextAlign.Center, 0.2f);
                else if (canTake) _canvas.Text("CLICK TO TAKE THIS CORNER", new Vector2(x, 30f), 10f, team, TextAlign.Center, 0.2f);
                int seat = i;
                if (canTake) HitArea(corner, () => _online.TakeSeat(seat));
            }
            _canvas.Text($"{room.Watchers}/{PunchRoomRules.MaxWatchers} WATCHING", new Vector2(0f, -60f), 11f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
            if (room.LastReason.Length > 0) _canvas.Text("LAST FIGHT: " + room.LastReason, new Vector2(0f, -110f), 13f, NeonPalette.Text, TextAlign.Center, 0.2f);
            if (_online.Fighting) _canvas.Text("THE FIGHT IS ON", new Vector2(0f, -170f), 18f, NeonPalette.Red, TextAlign.Center, 0.6f);

            var buttons = new System.Collections.Generic.List<(string, Color, System.Action, float)>();
            bool lastFight = _online.Mirror != null && _online.Mirror.Match == _match;
            if (lastFight && (_online.Fighting || _match.IsOver))
                buttons.Add((_online.Fighting ? "BACK TO THE FIGHT" : "THE LAST FIGHT", NeonPalette.Amber, () => _screen = Screen.Fight, 220f));
            if (waiting && mine >= 0)
            {
                buttons.Add((_online.MeReady ? "NOT READY" : "READY", NeonPalette.Teams[0], () => _online.SetReady(!_online.MeReady), 150f));
                buttons.Add(("LEAVE THE CORNER", NeonPalette.Bright, _online.LeaveSeat, 200f));
            }
            if (waiting && _online.IsHost)
            {
                buttons.Add((room.Config.Title ? "TITLE FIGHT" : "3 ROUNDS", NeonPalette.Bright, () => _online.SetTitle(!room.Config.Title), 160f));
                buttons.Add(("START", NeonPalette.Amber, _online.Start, 130f));
            }
            buttons.Add(("LEAVE THE ROOM", NeonPalette.Bright, _online.LeaveRoom, 180f));
            ButtonRow(0f, -260f, 42f, 12f, buttons.ToArray());
            DrawVoiceShareButton(-380f);
            if (waiting && _online.IsHost) DrawLobbyHint("START WHEN EVERY CORNER IS READY  ·  AN EMPTY CORNER IS THE COMPUTER'S");
        }

        private void DrawLobbyHint(string text) =>
            _canvas.Text(text, new Vector2(0f, -470f), 10f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
    }
}
