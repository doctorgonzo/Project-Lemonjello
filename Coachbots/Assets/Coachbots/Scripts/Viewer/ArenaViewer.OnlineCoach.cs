using System;
using System.Collections.Generic;
using System.Text;
using Coachbots.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Code coaching online (multiplayer phase 5; designer 2026-12-16). A room can run a best-of-3/5/7 series; between
    /// rounds comes a 150 s coaching break (everyone READY ends it early) where each seated player types a note and the
    /// server's AI rewrites their bot for the next round. After each round everyone sees what the other sides changed,
    /// and F2 opens the side-by-side diff. The online bot picker offers samples, your online library and your
    /// single-player coached bots (uploaded when picked).
    /// Break keys: type a note, Enter send (Shift+Enter new line), Ctrl+X cancel the rewrite, Ctrl+R ready (designer 2026-12-16), F3 your new version's
    /// code, Tab next revealed change, F2 its code, Esc leave.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private const string UploadPrefix = "upload:";

        private List<BotEntry> _onlineBots = new List<BotEntry>();
        /// <summary>The single-player bot id being uploaded, or null.</summary>
        private string _uploadPending;
        /// <summary>Where the bot picker stands when it's on a bot that isn't the seat's (an upload that failed).</summary>
        private string _pickCursor;
        private CoachStatusInfo _coachStatus;
        private float _coachStatusAt;
        private readonly StringBuilder _onlineNote = new StringBuilder();
        private RoundRevealInfo _lastReveal;
        private int _revealPick;
        private float _breakEndsAt;
        private string _botCodeWanted;
        private SeriesPhase _lastSeriesPhase;
        /// <summary>A reveal, coach status or order list that arrived in the lobby, ahead of the room state it belongs to.</summary>
        private bool _earlyReveal, _earlyCoach, _earlyOrders;
        /// <summary>A coach status has arrived since the last room state, so it is current for the series as it stands.</summary>
        private bool _coachSinceState;

        private bool InBreak => _room != null && _room.State == 2;
        private bool RoomScreenShown => _screen == NetScreen.Room && !(Online && !_roomScreenOverMatch);
        private bool RewritesKnown => _coachStatus != null && _coachStatus.RewritesPerHour > 0;
        private bool NoRewritesLeft => RewritesKnown && _coachStatus.RewritesLeft <= 0;

        private CoachPhase MyCoachPhase()
        {
            if (_coachStatus != null) return _coachStatus.Phase;
            int s = MySeat();
            return s >= 0 ? _room.Seats[s].Coach : CoachPhase.None;
        }

        // ============================================================ messages

        /// <summary>Series bookkeeping on every room state: the break clock, a fresh break, a fresh series.</summary>
        private void OnRoomStateCoach(RoomStateInfo r, bool entering, byte stateBefore)
        {
            if (entering)
            {
                // Someone joining mid-series is sent the latest reveal, orders and their coach status; keep any that came first.
                if (!_earlyReveal) { _lastReveal = null; _revealPick = 0; }
                if (!_earlyCoach) _coachStatus = null;
                if (!_earlyOrders) _lastMatchOrders = new List<OrderLogEntry>();
                _earlyReveal = _earlyCoach = _earlyOrders = false;
                _onlineNote.Clear();
                _uploadPending = null;
                _pickCursor = null;
                _botCodeWanted = null;
                _diffOpen = false;
                _lastSeriesPhase = SeriesPhase.None;
                if (_myUserId != null && _net != null) _net.Send(Codec.ListBots());
            }
            SeriesInfo x = r.Series ?? new SeriesInfo();
            if (x.Phase == SeriesPhase.Break || x.Phase == SeriesPhase.Late) _breakEndsAt = Time.unscaledTime + Mathf.Max(0f, x.SecondsLeft);
            bool wasBreak = _lastSeriesPhase == SeriesPhase.Break || _lastSeriesPhase == SeriesPhase.Late;
            if (x.Phase == SeriesPhase.Break && !wasBreak && _coachStatus != null && !_coachSinceState)
            {
                // A new break: the last break's result has already fought.
                _coachStatus.Phase = CoachPhase.None;
                _coachStatus.Progress = _coachStatus.Error = "";
                _coachStatus.NewBot = null;
            }
            if (x.Phase == SeriesPhase.Playing && x.Round <= 1 && _lastSeriesPhase != SeriesPhase.Playing) { _lastReveal = null; _revealPick = 0; }
            _lastSeriesPhase = x.Phase;
            _coachSinceState = false;
            // Back to waiting after a match or series: the versions coached during it are in the library now, so the bot
            // picker for the rematch can offer them.
            if (!entering && stateBefore != 0 && r.State == 0 && _myUserId != null && _welcomed && _net != null) _net.Send(Codec.ListBots());
        }

        /// <summary>The connection dropped: answers to what we asked on it will never come, and the series may move on without us.</summary>
        private void ForgetCoachRequests()
        {
            _uploadPending = null;
            _botCodeWanted = null;
            _coachSinceState = false;
            _lastSeriesPhase = SeriesPhase.None;
        }

        private void OnBotList(List<BotEntry> bots)
        {
            _onlineBots = bots.FindAll(b => b != null);
        }

        private void OnUploadReply(UploadReplyInfo r)
        {
            if (r.LocalId == _uploadPending) _uploadPending = null;
            if (!r.Ok || r.Bot == null)
            {
                ShowNetNote("UPLOAD FAILED: " + (string.IsNullOrEmpty(r.Error) ? "NO REASON GIVEN" : r.Error));
                return;
            }
            if (!_onlineBots.Exists(b => b.Id == r.Bot.Id)) _onlineBots.Insert(0, r.Bot);
            _pickCursor = null;
            if (_room != null && _room.State == 0 && MySeat() >= 0 && _net != null) _net.Send(Codec.PickBot(r.Bot.PickId));
        }

        private void OnCoachStatus(CoachStatusInfo s)
        {
            if (_screen == NetScreen.Title || s == null) return;
            // The note box empties when a rewrite we were waiting for lands, not when a finished one is sent again (a rejoin).
            bool landed = s.Phase == CoachPhase.Ready && _coachStatus != null && _coachStatus.Phase == CoachPhase.Rewriting;
            _coachStatus = s;
            _coachStatusAt = Time.unscaledTime;
            _coachSinceState = true;
            if (_screen == NetScreen.Lobby) _earlyCoach = true;
            if (landed) _onlineNote.Clear();
            if (s.Phase == CoachPhase.Ready && s.NewBot != null && !string.IsNullOrEmpty(s.NewBot.Id) && !_onlineBots.Exists(b => b.Id == s.NewBot.Id))
                _onlineBots.Insert(0, s.NewBot);
        }

        private void OnRoundReveal(RoundRevealInfo v)
        {
            if (_screen == NetScreen.Title || v == null) return;
            if (_screen == NetScreen.Lobby) _earlyReveal = true; // ahead of the room state: kept when the room opens
            _lastReveal = v;
            _revealPick = 0;
        }

        private void OnBotCode(BotCodeInfo c)
        {
            if (_botCodeWanted == null || c.Id != _botCodeWanted) return;
            _botCodeWanted = null;
            if (!string.IsNullOrEmpty(c.Error)) { ShowNetNote("NO CODE: " + c.Error); return; }
            if (!RoomScreenShown) return;
            OpenCodeDiff(c.ParentName, c.Name, c.ParentCode, c.Code, MySeat());
        }

        // ============================================================ code changes

        private void OpenCodeDiff(string oldName, string newName, string oldCode, string newCode, int side)
        {
            _diffOpen = true;
            _diffSide = Mathf.Clamp(side, 0, NeonPalette.Teams.Length - 1);
            _diffScroll = 0;
            _diffTitle = $"{(string.IsNullOrEmpty(oldName) ? "BEFORE" : oldName.ToUpperInvariant())}  →  {(newName ?? "").ToUpperInvariant()}";
            if (string.IsNullOrEmpty(newCode))
            {
                _diffRows.Clear();
                _diffAdded = _diffRemoved = 0;
                _diffStatus = "THE SERVER SENT NO CODE FOR THIS VERSION.";
                return;
            }
            BuildDiff(oldCode ?? "", newCode);
        }

        private void OpenRevealDiff()
        {
            if (_lastReveal == null || _lastReveal.Entries.Count == 0) return;
            _revealPick = Mathf.Clamp(_revealPick, 0, _lastReveal.Entries.Count - 1);
            RevealEntry e = _lastReveal.Entries[_revealPick];
            OpenCodeDiff(e.OldName, e.NewName, e.OldCode, e.NewCode, e.Robot);
        }

        private void CycleReveal(int d)
        {
            if (_lastReveal == null || _lastReveal.Entries.Count == 0) return;
            _revealPick = Wrap(_revealPick + d, _lastReveal.Entries.Count);
        }

        private void ViewMyNewVersion()
        {
            BotEntry b = _coachStatus?.NewBot;
            if (b == null || _net == null) return;
            _botCodeWanted = b.Id;
            _net.Send(Codec.GetBotCode(b.Id));
        }

        // ============================================================ bot picker

        /// <summary>Everything the seat's bot stepper cycles through: random, samples, your online library, then your
        /// single-player coached bots not uploaded yet.</summary>
        private List<(string key, string label)> PickChoices()
        {
            var list = new List<(string, string)> { ("", "RANDOM SAMPLE BOT") };
            foreach (string n in MatchSetup.SampleNames) list.Add((n, n.ToUpperInvariant()));
            foreach (BotEntry b in _onlineBots) list.Add((b.PickId, b.Name.ToUpperInvariant()));
            if (_myUserId != null)
                foreach (BotRecord r in Library.Bots)
                    if (IsUploadable(r)) list.Add((UploadPrefix + r.Id, r.Name.ToUpperInvariant() + " (UPLOAD)"));
            return list;
        }

        private bool IsUploadable(BotRecord r) =>
            !r.IsSample && !string.IsNullOrEmpty(r.Source) && !_onlineBots.Exists(b => b.LocalId == r.Id);

        private void CycleBot(int delta)
        {
            int s = MySeat();
            if (s < 0 || _room.State != 0) return;
            if (_uploadPending != null) { ShowNetNote("STILL UPLOADING YOUR BOT"); return; }
            List<(string key, string label)> choices = PickChoices();
            string at = _pickCursor != null && choices.Exists(c => c.key == _pickCursor) ? _pickCursor : _room.Seats[s].Bot ?? "";
            int i = Math.Max(0, choices.FindIndex(c => c.key == at));
            PickOnline(choices[Wrap(i + delta, choices.Count)].key);
        }

        private void PickOnline(string key)
        {
            _pickCursor = null;
            if (!key.StartsWith(UploadPrefix, StringComparison.Ordinal)) { _net.Send(Codec.PickBot(key)); return; }
            BotRecord r = Library.Find(key.Substring(UploadPrefix.Length));
            if (r == null || string.IsNullOrEmpty(r.Source)) return;
            _pickCursor = key;
            if (r.Source.Length > OnlineCoaching.MaxCodeChars) { ShowNetNote($"{r.Name} IS TOO BIG TO UPLOAD"); return; }
            _uploadPending = r.Id;
            _net.Send(Codec.UploadBot(new UploadBotInfo
            {
                LocalId = r.Id, Name = r.Name ?? "", BaseName = r.BaseName ?? "", Changes = r.Changes ?? "", Code = r.Source,
                Notes = r.Notes.ToArray(),
            }));
        }

        /// <summary>What a seat's bot is called on screen.</summary>
        private string SeatBotLabel(SeatInfo s)
        {
            if (!string.IsNullOrEmpty(s.BotName)) return s.BotName.ToUpperInvariant();
            if (string.IsNullOrEmpty(s.Bot)) return "RANDOM SAMPLE BOT";
            if (OnlineCoaching.IsLibrary(s.Bot))
            {
                BotEntry b = _onlineBots.Find(x => x.PickId == s.Bot);
                return b != null ? b.Name.ToUpperInvariant() : "LIBRARY BOT";
            }
            return s.Bot.ToUpperInvariant();
        }

        // ============================================================ break input

        private bool CanTypeOnlineNote =>
            InBreak && RoomScreenShown && !_diffOpen && MySeat() >= 0 && MyCoachPhase() != CoachPhase.Rewriting;

        /// <summary>Typing during a series break goes into your note box. Returns true if it took the character.</summary>
        private bool OnlineCoachTextInput(char ch)
        {
            if (!CanTypeOnlineNote) return false;
            if (ch == '\b') { if (_onlineNote.Length > 0) _onlineNote.Length--; return true; }
            if (ch is '\r' or '\n' or '\t' or (char)27) return true; // handled as keys
            if (char.IsControl(ch) || _onlineNote.Length >= OnlineCoaching.MaxNoteChars) return true;
            _onlineNote.Append(ch);
            return true;
        }

        /// <summary>Keys on the break screen.</summary>
        private void UpdateBreak(Keyboard k)
        {
            if (k == null) return;
            if (k.escapeKey.wasPressedThisFrame) { LeaveRoom(); return; }
            if (k.tabKey.wasPressedThisFrame) CycleReveal(1);
            if (k.f2Key.wasPressedThisFrame) { OpenRevealDiff(); return; }
            if (MySeat() < 0) return;
            if (k.f3Key.wasPressedThisFrame) ViewMyNewVersion();
            bool ctrl = k.leftCtrlKey.isPressed || k.rightCtrlKey.isPressed;
            if (ctrl && k.xKey.wasPressedThisFrame) CancelRewrite();
            if (ctrl && k.rKey.wasPressedThisFrame) BreakReady();
            if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)
            {
                bool shift = k.leftShiftKey.isPressed || k.rightShiftKey.isPressed;
                if (!shift) SendOnlineNote();
                else if (CanTypeOnlineNote && _onlineNote.Length < OnlineCoaching.MaxNoteChars) _onlineNote.Append('\n');
            }
        }

        /// <summary>Tab and F2 for the last reveal on the room screen after a series.</summary>
        private void UpdateRevealKeys(Keyboard k)
        {
            if (k == null || _lastReveal == null || _room.Series.Phase != SeriesPhase.Over) return;
            if (k.tabKey.wasPressedThisFrame) CycleReveal(1);
            if (k.f2Key.wasPressedThisFrame) OpenRevealDiff();
        }

        private void SendOnlineNote()
        {
            if (!InBreak || MySeat() < 0 || _net == null) return;
            if (MyCoachPhase() == CoachPhase.Rewriting) return;
            if (_room.Series.Phase != SeriesPhase.Break) { ShowNetNote("THE BREAK IS OVER  ·  NO NEW REWRITES"); return; }
            if (NoRewritesLeft) { ShowNetNote("NO REWRITES LEFT THIS HOUR"); return; }
            string note = _onlineNote.ToString().Trim();
            if (note.Length == 0) { ShowNetNote("TYPE A NOTE FOR THE AI FIRST"); return; }
            _net.Send(Codec.CoachNote(note));
            // Show it as running until the server's status arrives.
            _coachStatus ??= new CoachStatusInfo();
            _coachStatus.Phase = CoachPhase.Rewriting;
            _coachStatus.Note = note;
            _coachStatus.Progress = "Starting";
            _coachStatus.Error = "";
            _coachStatus.NewBot = null;
            _coachStatus.Seconds = 0f;
            _coachStatusAt = Time.unscaledTime;
        }

        private void CancelRewrite()
        {
            if (MyCoachPhase() != CoachPhase.Rewriting || _net == null) return;
            _net.Send(Codec.CancelCoach());
        }

        private void BreakReady()
        {
            int s = MySeat();
            if (s < 0 || !InBreak || _net == null) return;
            _net.Send(Codec.SetReady(!_room.Seats[s].Ready));
        }

        // ============================================================ helpers for drawing

        private string SideName(int side)
        {
            if (_room == null) return "";
            if (_room.Config.Teams) return $"TEAM {side + 1}";
            if (side < 0 || side >= _room.Seats.Length) return $"SIDE {side + 1}";
            SeatInfo s = _room.Seats[side];
            if (s.Taken) return s.Name.ToUpperInvariant();
            return !string.IsNullOrEmpty(s.BotName) ? s.BotName.ToUpperInvariant() : $"SEAT {side + 1}";
        }

        private static Color SideColor(int side) => side >= 0 && side < NeonPalette.Teams.Length ? NeonPalette.Teams[side] : NeonPalette.Text;

        private static string WinsText(SeriesInfo x) => string.Join(" - ", x.Wins);

        private string SeriesResultText(SeriesInfo x)
        {
            if (x.Winner < 0) return $"SERIES DRAWN  {WinsText(x)}";
            return $"{SideName(x.Winner)} {(_room.Config.Teams ? "WIN" : "WINS")} THE SERIES  {WinsText(x)}";
        }

        /// <summary>The series tag for the match HUD's status line.</summary>
        private string OnlineSeriesTag
        {
            get
            {
                if (_room == null || _room.Series == null || _room.Series.BestOf <= 1 || _room.Series.Round <= 0) return "";
                return $"  ·  ROUND {_room.Series.Round}  ·  BEST OF {_room.Series.BestOf}  ·  {WinsText(_room.Series)}";
            }
        }

        private static string Clock(float seconds)
        {
            int t = Mathf.Max(0, Mathf.CeilToInt(seconds));
            return $"{t / 60}:{t % 60:00}";
        }

        /// <summary>Cuts a single line to fit (the stroke font is monospaced).</summary>
        private static string Fit(string s, float height, float maxWidth)
        {
            s = (s ?? "").Replace("\r", "").Replace('\n', ' ').Trim();
            if (StrokeFont.Measure(s, height) <= maxWidth) return s;
            int keep = Mathf.Max(1, Mathf.FloorToInt(maxWidth / height) - 3);
            return s.Substring(0, Mathf.Min(s.Length, keep)) + "...";
        }

        private static IEnumerable<string> ChangeLines(string changes)
        {
            foreach (string raw in (changes ?? "").Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim().TrimStart('-', '*', '•').Trim();
                if (line.Length > 0) yield return line;
            }
        }

        private static string CoachPhaseLabel(CoachPhase p) =>
            p == CoachPhase.Rewriting ? "REWRITING" : p == CoachPhase.Ready ? "NEW VERSION READY" : p == CoachPhase.Failed ? "FAILED" : "NO REWRITE YET";

        private static Color CoachPhaseColor(CoachPhase p) =>
            p == CoachPhase.Rewriting ? NeonPalette.Amber : p == CoachPhase.Ready ? NeonPalette.Energy : p == CoachPhase.Failed ? NeonPalette.Red : NeonPalette.TextDim;

        // ============================================================ the break screen

        /// <summary>The room screen during a series break: score, clock, seats, your coaching and the last round's changes.</summary>
        private void DrawSeriesBreak(float w, float cx, int mine)
        {
            SeriesInfo x = _room.Series;

            // Series banner: format on the left, wins per side in the middle, the clock on the right.
            _canvas.Text($"BEST OF {x.BestOf}  ·  FIRST TO {x.BestOf / 2 + 1}", new Vector2(60f, 768f), 10f, NeonPalette.TextDim, TextAlign.Left, 0.2f);
            _canvas.Text($"ROUND {x.Round} NEXT", new Vector2(60f, 742f), 13f, NeonPalette.Bright, TextAlign.Left, 0.5f);
            int sides = x.Wins.Length;
            float segW = sides > 0 ? Mathf.Min(220f, 700f / sides) : 0f;
            for (int i = 0; i < sides; i++)
            {
                float sx = cx - segW * sides * 0.5f + segW * (i + 0.5f);
                Color c = SideColor(i);
                _canvas.Text(Fit(SideName(i), 9f, segW - 10f), new Vector2(sx, 770f), 9f, c, TextAlign.Center, 0.3f);
                _canvas.Text(x.Wins[i].ToString(), new Vector2(sx, 736f), 26f, c, TextAlign.Center, 1f);
            }
            float left = _breakEndsAt - Time.unscaledTime;
            if (x.Phase == SeriesPhase.Late)
            {
                var names = new List<string>();
                foreach (SeatInfo s in _room.Seats) if (s.Taken && s.Coach == CoachPhase.Rewriting) names.Add(s.Name.ToUpperInvariant());
                string who = names.Count == 0 ? "WAITING FOR THE LAST REWRITES" : $"WAITING FOR {string.Join(" AND ", names)}'S REWRITE{(names.Count > 1 ? "S" : "")}";
                _canvas.Text(Fit(who, 9f, 420f), new Vector2(w - 60f, 768f), 9f, NeonPalette.Amber, TextAlign.Right, 0.4f);
                _canvas.Text(Clock(left), new Vector2(w - 60f, 736f), 22f, NeonPalette.Amber, TextAlign.Right, 0.8f);
            }
            else
            {
                _canvas.Text("COACHING BREAK", new Vector2(w - 60f, 768f), 9f, NeonPalette.TextDim, TextAlign.Right, 0.2f);
                _canvas.Text(Clock(left), new Vector2(w - 60f, 736f), 22f, left < 20f ? NeonPalette.Amber : NeonPalette.Bright, TextAlign.Right, 0.8f);
            }

            // Round history, oldest first.
            float hx = cx - x.RoundWinners.Length * 110f;
            for (int i = 0; i < x.RoundWinners.Length; i++)
            {
                int win = x.RoundWinners[i];
                string label = $"R{i + 1}: {(win < 0 ? "DRAW" : Fit(SideName(win), 8f, 170f))}";
                Color c = win < 0 ? NeonPalette.TextDim : SideColor(win);
                _canvas.Text(label, new Vector2(hx + 110f + i * 220f, 712f), 8f, NeonPalette.WithAlpha(c, 0.85f), TextAlign.Center, 0.2f);
            }

            // Seats.
            int n = _room.Seats.Length;
            float gap = 20f, cardW = Mathf.Min(340f, (w - 120f - gap * (n - 1)) / n);
            float x0 = cx - (cardW * n + gap * (n - 1)) * 0.5f;
            for (int i = 0; i < n; i++) DrawBreakSeat(i, new Rect(x0 + i * (cardW + gap), 590f, cardW, 100f), mine);

            // Your coaching (or a note for watchers) on the left, the last round's changes on the right.
            Rect lp = new Rect(40f, 100f, 740f, 470f), rp = new Rect(820f, 100f, 740f, 470f);
            if (mine >= 0) DrawOnlineCoachPanel(lp, mine);
            else
            {
                _canvas.FillRect(lp.min, lp.max, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.3f));
                _canvas.Rect(lp.min, lp.max, 1.2f, NeonPalette.WithAlpha(NeonPalette.Border, 0.5f), 0.3f);
                _canvas.Text("YOU'RE WATCHING", new Vector2(lp.center.x, lp.center.y + 30f), 16f, NeonPalette.Text, TextAlign.Center, 0.5f);
                _canvas.Text("THE PLAYERS ARE COACHING THEIR BOTS FOR THE NEXT ROUND", new Vector2(lp.center.x, lp.center.y - 4f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
                _canvas.Text("WHAT THEY CHANGED IS REVEALED AFTER THE ROUND", new Vector2(lp.center.x, lp.center.y - 24f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
            }
            DrawRevealPanel(rp);
        }

        private void DrawBreakSeat(int i, Rect r, int mine)
        {
            SeatInfo s = _room.Seats[i];
            Color team = SideColor(i);
            bool isMine = i == mine;
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(team, isMine ? 0.08f : 0.03f));
            _canvas.Rect(r.min, r.max, isMine ? 2.4f : 1.4f, NeonPalette.WithAlpha(team, isMine ? 1f : 0.6f), isMine ? 1f : 0.4f);
            string head = $"SEAT {i + 1}" + (_room.Config.Teams ? (i % 2 == 0 ? "  ·  TEAM 1" : "  ·  TEAM 2") : "") + (isMine ? "  ·  YOU" : "");
            _canvas.Text(head, new Vector2(r.center.x, r.yMax - 16f), 8f, team, TextAlign.Center, 0.3f);
            _canvas.Text(Fit(s.Taken ? s.Name.ToUpperInvariant() : "AI FILL-IN", 13f, r.width - 20f), new Vector2(r.center.x, r.yMax - 38f), 13f, NeonPalette.Bright, TextAlign.Center, 0.6f);
            _canvas.Text(Fit(SeatBotLabel(s), 8f, r.width - 20f), new Vector2(r.center.x, r.yMax - 56f), 8f, NeonPalette.Text, TextAlign.Center, 0.2f);
            if (!s.Taken)
            {
                _canvas.Text("KEEPS ITS BOT", new Vector2(r.center.x, r.yMin + 14f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
                return;
            }
            string coach = CoachPhaseLabel(s.Coach) + (s.Coach == CoachPhase.Rewriting ? new string('.', 1 + (int)(Time.unscaledTime * 3f) % 3) : "");
            _canvas.Text(coach, new Vector2(r.center.x, r.yMin + 26f), 9.5f, CoachPhaseColor(s.Coach), TextAlign.Center, 0.5f);
            string ready = !s.Connected ? "DISCONNECTED" : s.Ready ? "READY" : "NOT READY";
            Color rc = !s.Connected ? NeonPalette.Amber : s.Ready ? NeonPalette.Energy : NeonPalette.TextDim;
            _canvas.Text(ready, new Vector2(r.center.x, r.yMin + 9f), 8f, rc, TextAlign.Center, 0.4f);
        }

        /// <summary>Your coaching panel: note box, the rewrite's progress or result, rewrites left, and the buttons.</summary>
        private void DrawOnlineCoachPanel(Rect r, int mine)
        {
            SeatInfo seat = _room.Seats[mine];
            Color team = SideColor(mine);
            CoachPhase phase = MyCoachPhase();
            bool rewriting = phase == CoachPhase.Rewriting;
            bool late = _room.Series.Phase == SeriesPhase.Late;
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.45f));
            _canvas.Rect(r.min, r.max, 2f, NeonPalette.WithAlpha(team, 0.85f), 0.8f);

            float x0 = r.xMin + 20f, top = r.yMax;
            _canvas.Text("COACH YOUR BOT", new Vector2(x0, top - 30f), 12f, team, TextAlign.Left, 0.6f);
            _canvas.Text(Fit(SeatBotLabel(seat), 12f, r.width - 240f), new Vector2(r.xMax - 20f, top - 30f), 12f, NeonPalette.Bright, TextAlign.Right, 0.5f);
            string count = RewritesKnown ? $"{_coachStatus.RewritesLeft} REWRITES LEFT THIS HOUR" : $"{OnlineCoaching.RewritesPerHour} REWRITES PER HOUR";
            _canvas.Text(count, new Vector2(x0, top - 54f), 9f, NoRewritesLeft ? NeonPalette.Amber : NeonPalette.Text, TextAlign.Left, 0.3f);
            _canvas.Text($"MODEL {OnlineCoaching.Model.ToUpperInvariant()}", new Vector2(r.xMax - 20f, top - 54f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);

            // Note box.
            Rect box = new Rect(r.xMin + 20f, top - 262f, r.width - 40f, 180f);
            _canvas.FillRect(box.min, box.max, NeonPalette.WithAlpha(NeonPalette.Background, 0.7f));
            _canvas.Rect(box.min, box.max, rewriting ? 1f : 1.6f, NeonPalette.WithAlpha(team, rewriting ? 0.25f : 0.7f), 0.3f);
            _canvas.Text("YOUR NOTE FOR THE AI", new Vector2(box.xMin + 10f, box.yMax + 8f), 8f, NeonPalette.TextDim, TextAlign.Left, 0.1f);
            string text = rewriting ? _coachStatus?.Note ?? "" : _onlineNote.ToString();
            bool caret = !rewriting && (Time.unscaledTime * 2f) % 2f < 1f;
            Vector2 at = new Vector2(box.xMin + 12f, box.yMax - 24f);
            if (string.IsNullOrEmpty(text) && !rewriting)
                DrawLeftWrapped("E.G. KEEP YOUR FRONT ARMOR TOWARD THE ENEMY AND STOP CHASING PICKUPS UNDER FIRE" + (caret ? "|" : ""), at, box.width - 24f, 11f, NeonPalette.WithAlpha(NeonPalette.TextDim, 0.6f), 7);
            else
                DrawLeftWrapped(text + (caret ? "|" : ""), at, box.width - 24f, 11f, rewriting ? NeonPalette.TextDim : NeonPalette.Bright, 8);
            _canvas.Text($"{text.Length}/{OnlineCoaching.MaxNoteChars}", new Vector2(box.xMax - 8f, box.yMin + 8f), 7f, NeonPalette.TextDim, TextAlign.Right, 0.1f);

            // Status under the box.
            float y = box.yMin - 30f;
            switch (phase)
            {
                case CoachPhase.Rewriting:
                {
                    float t = (_coachStatus?.Seconds ?? 0f) + (Time.unscaledTime - _coachStatusAt);
                    string progress = string.IsNullOrEmpty(_coachStatus?.Progress) ? "REWRITING" : _coachStatus.Progress.ToUpperInvariant();
                    DrawSpinner(new Vector2(x0 + 20f, y - 6f), team);
                    _canvas.Text(Fit(progress, 12f, r.width - 160f) + "...", new Vector2(x0 + 52f, y - 12f), 12f, team, TextAlign.Left, 0.6f);
                    _canvas.Text($"{t:0}S", new Vector2(r.xMax - 24f, y - 12f), 12f, NeonPalette.TextDim, TextAlign.Right, 0.2f);
                    _canvas.Text("USUALLY TAKES ABOUT A MINUTE  ·  CTRL+X CANCELS IT", new Vector2(x0 + 4f, y - 46f), 8f, NeonPalette.TextDim, TextAlign.Left, 0.1f);
                    break;
                }
                case CoachPhase.Ready:
                {
                    string name = _coachStatus?.NewBot?.Name ?? SeatBotLabel(seat);
                    _canvas.Text(Fit($"NEW VERSION READY: {name.ToUpperInvariant()}", 13f, r.width - 220f), new Vector2(x0 + 4f, y - 12f), 13f, team, TextAlign.Left, 0.9f);
                    _canvas.Text("IT FIGHTS NEXT ROUND", new Vector2(r.xMax - 24f, y - 12f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
                    string changes = _coachStatus?.NewBot?.Changes;
                    DrawChanges("WHAT THE AI CHANGED", string.IsNullOrEmpty(changes) ? "(No change list came back.)" : changes, r, y - 46f, NeonPalette.Text, true);
                    break;
                }
                case CoachPhase.Failed:
                {
                    _canvas.Text("NO NEW VERSION", new Vector2(x0 + 4f, y - 12f), 13f, NeonPalette.Red, TextAlign.Left, 0.9f);
                    string err = string.IsNullOrEmpty(_coachStatus?.Error) ? "THE REWRITE FAILED." : _coachStatus.Error.ToUpperInvariant();
                    DrawLeftWrapped(err, new Vector2(x0 + 4f, y - 40f), r.width - 48f, 9f, NeonPalette.Amber, 4);
                    DrawBreakBlocker(r, late, "EDIT THE NOTE AND PRESS ENTER TO TRY AGAIN  ·  YOUR BOT FIGHTS AS IT IS OTHERWISE");
                    break;
                }
                default:
                    DrawLeftWrapped("TELL THE AI WHAT TO CHANGE, THEN PRESS ENTER. IT REWRITES YOUR BOT'S CODE ON THE SERVER AND THE NEW VERSION FIGHTS NEXT ROUND.",
                        new Vector2(x0 + 4f, y - 12f), r.width - 48f, 9f, NeonPalette.TextDim, 3);
                    DrawBreakBlocker(r, late, null);
                    break;
            }

            // Buttons.
            float bw = (r.width - 40f - 18f) / 4f, by = r.yMin + 12f;
            bool canSend = !rewriting && !late && !NoRewritesLeft;
            NetButton(new Rect(x0, by, bw, 38f), "SEND TO AI  ·  ENTER", team, canSend, SendOnlineNote, false, 8f);
            NetButton(new Rect(x0 + (bw + 6f), by, bw, 38f), "CANCEL  ·  CTRL+X", NeonPalette.Amber, rewriting, CancelRewrite, false, 8f);
            NetButton(new Rect(x0 + (bw + 6f) * 2f, by, bw, 38f), "VIEW CHANGES  ·  F3", team, phase == CoachPhase.Ready && _coachStatus?.NewBot != null, ViewMyNewVersion, false, 8f);
            NetButton(new Rect(x0 + (bw + 6f) * 3f, by, bw, 38f), seat.Ready ? "NOT READY  ·  CTRL+R" : "READY  ·  CTRL+R", seat.Ready ? NeonPalette.TextDim : NeonPalette.Energy, true, BreakReady, !seat.Ready, 8f);
        }

        /// <summary>Why a note can't be sent now (or a hint), just above the buttons.</summary>
        private void DrawBreakBlocker(Rect r, bool late, string hint)
        {
            string msg = late ? "THE BREAK IS OVER  ·  NO NEW REWRITES" : NoRewritesLeft ? "NO REWRITES LEFT THIS HOUR  ·  YOUR BOT FIGHTS AS IT IS" : hint;
            if (msg == null) return;
            _canvas.Text(msg, new Vector2(r.xMin + 24f, r.yMin + 66f), 8.5f, late || NoRewritesLeft ? NeonPalette.Amber : NeonPalette.TextDim, TextAlign.Left, 0.2f);
        }

        /// <summary>The last round's code changes, one block per changed robot; click or Tab selects, F2 opens the diff.</summary>
        private void DrawRevealPanel(Rect r)
        {
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.PanelFill, 0.3f));
            _canvas.Rect(r.min, r.max, 1.2f, NeonPalette.WithAlpha(NeonPalette.Border, 0.6f), 0.3f);
            float x0 = r.xMin + 20f, top = r.yMax;
            if (_lastReveal == null)
            {
                _canvas.Text("CODE CHANGES", new Vector2(x0, top - 30f), 11f, NeonPalette.Text, TextAlign.Left, 0.4f);
                _canvas.Text("WHAT EACH SIDE CHANGED IS REVEALED HERE AFTER EACH ROUND", new Vector2(r.center.x, r.center.y), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
                return;
            }
            _canvas.Text($"CODE CHANGES THAT FOUGHT IN ROUND {_lastReveal.Round}", new Vector2(x0, top - 30f), 11f, NeonPalette.Bright, TextAlign.Left, 0.5f);
            int n = _lastReveal.Entries.Count;
            if (n == 0)
            {
                _canvas.Text($"NO ONE CHANGED THEIR BOT FOR ROUND {_lastReveal.Round}", new Vector2(r.center.x, r.center.y), 10f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
                return;
            }
            _canvas.Text("TAB NEXT  ·  F2 VIEW CODE", new Vector2(r.xMax - 20f, top - 30f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
            _revealPick = Mathf.Clamp(_revealPick, 0, n - 1);
            float areaTop = top - 46f, areaBottom = r.yMin + 10f;
            float per = Mathf.Min(200f, (areaTop - areaBottom) / n);
            for (int i = 0; i < n; i++)
            {
                RevealEntry e = _lastReveal.Entries[i];
                Rect er = new Rect(r.xMin + 12f, areaTop - per * (i + 1) + 4f, r.width - 24f, per - 8f);
                bool sel = i == _revealPick;
                Color c = SideColor(e.Robot);
                _canvas.FillRect(er.min, er.max, NeonPalette.WithAlpha(c, sel ? 0.08f : 0.02f));
                _canvas.Rect(er.min, er.max, sel ? 1.8f : 1f, NeonPalette.WithAlpha(c, sel ? 0.9f : 0.35f), sel ? 0.6f : 0.1f);
                float y = er.yMax - 20f;
                string who = string.IsNullOrEmpty(e.Player) ? SideName(e.Robot) : e.Player.ToUpperInvariant();
                _canvas.Text(Fit($"{who}: {e.OldName.ToUpperInvariant()}  →  {e.NewName.ToUpperInvariant()}", 10f, er.width - 200f), new Vector2(er.xMin + 12f, y), 10f, c, TextAlign.Left, sel ? 0.7f : 0.4f);
                int idx = i;
                NetButton(new Rect(er.xMax - 170f, er.yMax - 32f, 160f, 26f), "VIEW CODE  ·  F2", c, true, () => { _revealPick = idx; OpenRevealDiff(); }, false, 8f);
                y -= 22f;
                if (!string.IsNullOrEmpty(e.Note) && y > er.yMin + 8f)
                {
                    _canvas.Text(Fit($"\"{e.Note.ToUpperInvariant()}\"", 8.5f, er.width - 24f), new Vector2(er.xMin + 12f, y), 8.5f, NeonPalette.Text, TextAlign.Left, 0.2f);
                    y -= 17f;
                }
                foreach (string line in ChangeLines(e.Changes))
                {
                    if (y < er.yMin + 8f) break;
                    _canvas.Text("·", new Vector2(er.xMin + 14f, y), 9f, NeonPalette.TextDim, TextAlign.Left, 0.2f);
                    _canvas.Text(Fit(line.ToUpperInvariant(), 8f, er.width - 44f), new Vector2(er.xMin + 28f, y), 8f, NeonPalette.TextDim, TextAlign.Left, 0.15f);
                    y -= 14f;
                }
                _netHits.Add((er, () => _revealPick = idx));
            }
        }

        /// <summary>The series result and the last round's changes on the room screen once the series is over.</summary>
        private void DrawSeriesOver(float cx)
        {
            SeriesInfo x = _room.Series;
            Color c = x.Winner < 0 ? NeonPalette.Text : SideColor(x.Winner);
            _canvas.Text(SeriesResultText(x) + $"  ·  BEST OF {x.BestOf}", new Vector2(cx, 306f), 11f, c, TextAlign.Center, 0.6f);
            DrawOrderReveal(cx, 290f, 2);
            if (_lastReveal == null || _lastReveal.Entries.Count == 0) return;
            int n = _lastReveal.Entries.Count;
            _revealPick = Mathf.Clamp(_revealPick, 0, n - 1);
            _canvas.Text($"CODE CHANGES THAT FOUGHT IN ROUND {_lastReveal.Round}" + (n > 1 ? "  ·  TAB SELECT" : "") + "  ·  F2 VIEW CODE", new Vector2(cx, 236f), 8f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
            // Two lines at a time, keeping the selected one in view.
            int first = Mathf.Clamp(_revealPick - 1, 0, Mathf.Max(0, n - 2));
            for (int i = first, row = 0; i < n && row < 2; i++, row++)
            {
                RevealEntry e = _lastReveal.Entries[i];
                bool sel = i == _revealPick;
                string who = string.IsNullOrEmpty(e.Player) ? SideName(e.Robot) : e.Player.ToUpperInvariant();
                string first1 = "";
                foreach (string line in ChangeLines(e.Changes)) { first1 = "  ·  " + line.ToUpperInvariant(); break; }
                string text = Fit($"{(sel ? "> " : "")}{who}: {e.OldName.ToUpperInvariant()}  →  {e.NewName.ToUpperInvariant()}{first1}", 8f, 900f);
                _canvas.Text(text, new Vector2(cx, 222f - row * 13f), 8f, NeonPalette.WithAlpha(SideColor(e.Robot), sel ? 1f : 0.6f), TextAlign.Center, sel ? 0.4f : 0.15f);
            }
        }
    }
}
