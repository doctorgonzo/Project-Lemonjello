using System;
using System.Collections.Generic;
using System.Text;
using Coachbots.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// The coach screen between rounds. Type a note for either robot, send it to the AI, read what
    /// it changed, then rematch on the same seed to see the difference.
    /// Keys: Tab switch robot, Enter send (Shift+Enter new line), F5 rematch, Esc back.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        [Header("Coaching")]
        [SerializeField] private string coachModel = "claude-opus-5-5";
        [Tooltip("low, medium, high, xhigh or max. Higher thinks longer and costs more.")]
        [SerializeField] private string coachEffort = "medium";

        private enum CoachState { Editing, Waiting, Done, Failed }

        private sealed class CoachSlot
        {
            public readonly StringBuilder Note = new StringBuilder();
            public CoachState State;
            public string Progress = "";
            public string Error;
            public List<string> CompileErrors = new List<string>();
            public string Changes;
            public string SentNote;
            public BotRecord Result;
            public float StartedAt, FinishedAt;
            public string RequestId;
            public long TokensIn, TokensOut;
        }

        private const int MaxNoteChars = 600;
        private BotLibrary _library;
        private CoachLink _link;
        private bool _coachOpen;
        private int _coachSide;
        private readonly CoachSlot[] _slots = { new CoachSlot(), new CoachSlot(), new CoachSlot(), new CoachSlot() };
        /// <summary>Robots that can be coached: the ones in the last match.</summary>
        private int CoachCount => _match != null ? _match.Robots.Count : 2;
        private readonly List<(Rect rect, Action action)> _coachHits = new List<(Rect, Action)>();

        private BotLibrary Library => _library ??= new BotLibrary();
        [Tooltip("Local play asks the game server for its AI even on this machine, the way a friend's build does (it has no coach helper). Needs a sign-in under PLAY ONLINE. For trying that path in the editor.")]
        [SerializeField] private bool localAiThroughServer;

        private CoachLink Link => _link ??= new CoachLink { Server = AiServer, ServerOnly = localAiThroughServer };

        /// <summary>
        /// Where local play's AI asks on a machine with no coach helper (a friend's build): the server the game points at,
        /// with this server's saved sign-in (designer 2026-12-17: local play uses the real AI too).
        /// </summary>
        private (string serverBase, string token) AiServer() => (ServerBase, _sessionToken ?? LoadSession().token);

        private void OnEnable()
        {
            if (Keyboard.current != null) Keyboard.current.onTextInput += OnTextInput;
        }

        private void OnDisable()
        {
            if (Keyboard.current != null) Keyboard.current.onTextInput -= OnTextInput;
            _link?.Dispose();
            _link = null;
        }

        private void OpenCoach(int side)
        {
            if (_match == null) return;
            _coachOpen = true;
            _coachSide = side;
            _paused = true;
            for (int i = 0; i < _slots.Length; i++)
                if (_slots[i].State != CoachState.Waiting) { _slots[i].State = CoachState.Editing; }
            Link.EnsureRunning(); // warm up the helper while the coach types
        }

        private void CloseCoach()
        {
            _coachOpen = false;
            _paused = false;
            _overSince = Time.unscaledTime; // restart the auto-next countdown instead of jumping straight on
        }

        // ------------------------------------------------------------ input

        private void OnTextInput(char ch)
        {
            if (NetTextInput(ch)) { TypeSound(ch); return; }
            if (!_coachOpen && OrderTextInput(ch)) { TypeSound(ch); return; }
            if (!_coachOpen || _diffOpen) return;
            CoachSlot s = _slots[_coachSide];
            if (s.State == CoachState.Waiting) return;
            if (ch == '\b') { if (s.Note.Length > 0) s.Note.Length--; Retype(s); TypeSound(ch); return; }
            if (ch == '\r' || ch == '\n' || ch == '\t' || ch == 27) return; // handled as keys
            if (char.IsControl(ch) || s.Note.Length >= MaxNoteChars) return;
            s.Note.Append(ch);
            Retype(s);
            TypeSound(ch);
        }

        /// <summary>Typing after a result starts a fresh note for the next round.</summary>
        private static void Retype(CoachSlot s)
        {
            if (s.State == CoachState.Done || s.State == CoachState.Failed) s.State = CoachState.Editing;
        }

        private void UpdateCoach()
        {
            Keyboard k = Keyboard.current;
            if (k != null)
            {
                bool shift = k.leftShiftKey.isPressed || k.rightShiftKey.isPressed;
                if (k.tabKey.wasPressedThisFrame) _coachSide = (_coachSide + 1) % CoachCount;
                if (k.escapeKey.wasPressedThisFrame) { CloseCoach(); return; }
                if (k.f5Key.wasPressedThisFrame) { Rematch(); return; }
                if (k.f2Key.wasPressedThisFrame) { OpenDiff(_coachSide); return; }
                if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)
                {
                    CoachSlot s = _slots[_coachSide];
                    if (shift) { if (s.State != CoachState.Waiting && s.Note.Length < MaxNoteChars) { s.Note.Append('\n'); Retype(s); } }
                    else if (s.State == CoachState.Editing) SendNote(_coachSide);
                    else if (s.State == CoachState.Done) { Rematch(); return; }
                }
            }

            Mouse m = Mouse.current;
            if (m != null && m.leftButton.wasPressedThisFrame)
            {
                Vector2 world = _cam.ScreenToWorldPoint(m.position.ReadValue());
                foreach ((Rect rect, Action action) in _coachHits)
                {
                    if (!rect.Contains(world)) continue;
                    action();
                    break;
                }
            }
        }

        private void Rematch()
        {
            if (InSeries && _roundRecorded && !SeriesDecided) { NextRound(); return; }
            _coachOpen = false;
            _paused = false;
            if (SeriesDecided && _roundRecorded) { EnterSetup(); return; }
            NewMatch(seed);
        }

        private string RematchLabel =>
            InSeries && _roundRecorded ? (SeriesDecided ? "SERIES OVER  ·  NEW SERIES" : $"START ROUND {_seriesRound + 1}  ·  F5") : "REMATCH  ·  F5";

        // ------------------------------------------------------------ the AI round trip

        private void SendNote(int side)
        {
            CoachSlot s = _slots[side];
            BotRecord bot = Library.Bots[_botPicked[side]];
            s.SentNote = s.Note.ToString().Trim();
            s.State = CoachState.Waiting;
            s.Progress = "Starting";
            s.Error = null; s.Changes = null; s.Result = null; s.CompileErrors.Clear();
            s.StartedAt = Time.unscaledTime;
            string summary = _match != null ? MatchSummary.Build(_match, side, _arenas[_arenaPicked].Name) : "";

            if (bot.Source == null)
            {
                // Samples are compiled into the game; get their source (base class included) from the helper first.
                s.Progress = "Reading the current code";
                s.RequestId = Link.Send(new CoachHostRequest { op = "sample", name = bot.BaseName }, reply =>
                {
                    if (!reply.ok || string.IsNullOrEmpty(reply.code)) { Fail(s, reply.error ?? "Couldn't read the bot's source."); return; }
                    bot.Source = reply.code;
                    Ask(s, bot, summary);
                });
            }
            else Ask(s, bot, summary);
        }

        private void Ask(CoachSlot s, BotRecord bot, string summary)
        {
            var req = new CoachHostRequest
            {
                op = "coach", botName = bot.Name, code = bot.Source, summary = summary, note = s.SentNote,
                model = coachModel, effort = coachEffort, previousNotes = new List<string>(bot.Notes),
            };
            s.RequestId = Link.Send(req, reply => OnCoachResult(s, bot, reply), progress => s.Progress = progress.text ?? s.Progress);
        }

        private void OnCoachResult(CoachSlot s, BotRecord parent, CoachHostReply r)
        {
            s.FinishedAt = Time.unscaledTime;
            s.TokensIn = r.inputTokens + r.cacheReadTokens + r.cacheWriteTokens;
            s.TokensOut = r.outputTokens;
            s.Changes = r.changes;
            s.CompileErrors = r.compileErrors ?? new List<string>();
            if (!r.ok) { Fail(s, r.error ?? "Something went wrong."); return; }
            try
            {
                byte[] dll = Convert.FromBase64String(r.assemblyBase64);
                BotRecord rec = Library.AddCoached(parent, s.SentNote, r.code, r.changes, dll, r.botTypeName);
                s.Result = rec;
                s.State = CoachState.Done;
                s.Note.Clear();
                // The coached side now fields the new version.
                int side = Array.IndexOf(_slots, s);
                int idx = Library.IndexOf(rec);
                _botSel[side] = idx + 1;
                _botPicked[side] = idx;
            }
            catch (Exception e) { Fail(s, "Couldn't load the new bot: " + e.Message); }
        }

        private static void Fail(CoachSlot s, string error)
        {
            s.State = CoachState.Failed;
            s.Error = error;
            s.FinishedAt = Time.unscaledTime;
        }

        // ------------------------------------------------------------ drawing

        private void DrawCoach()
        {
            _coachHits.Clear();
            float w = _cfg.ArenaWidth, h = _cfg.ArenaHeight;
            for (float x = 100f; x < w; x += 100f) _canvas.Line(new Vector2(x, 0f), new Vector2(x, h), 1f, NeonPalette.GridMinor, 0f);
            for (float y = 100f; y < h; y += 100f) _canvas.Line(new Vector2(0f, y), new Vector2(w, y), 1f, NeonPalette.GridMinor, 0f);
            _canvas.Rect(Vector2.zero, new Vector2(w, h), 2.5f, NeonPalette.Border, 1f);

            _canvas.Text("COACHING", new Vector2(w * 0.5f, 850f), 28f, NeonPalette.Bright, TextAlign.Center, 1.2f);
            if (_match?.Result != null)
            {
                MatchResult res = _match.Result;
                string head = res.Winner < 0 ? "LAST MATCH: DRAW" : $"LAST MATCH: {WinnerName(res.Winner)} WON";
                _canvas.Text($"{head}  ·  {res.Reason.ToUpperInvariant()}  ·  {_arenas[_arenaPicked].Name.ToUpperInvariant()}", new Vector2(w * 0.5f, 818f), 10f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
            }
            else if (_match != null)
                _canvas.Text($"MATCH STOPPED AT {FormatTime(_match.Time)}", new Vector2(w * 0.5f, 818f), 10f, NeonPalette.TextDim, TextAlign.Center, 0.2f);

            // Two columns at a time; with 3-4 robots, Tab pages to the pair holding the robot being coached.
            int first = (_coachSide / 2) * 2;
            DrawCoachColumn(first, new Rect(40f, 150f, 740f, 640f));
            if (first + 1 < CoachCount) DrawCoachColumn(first + 1, new Rect(820f, 150f, 740f, 640f));
            if (CoachCount > 2)
                _canvas.Text($"ROBOTS {first + 1}-{Mathf.Min(first + 2, CoachCount)} OF {CoachCount}  ·  TAB FOR THE NEXT ROBOT", new Vector2(w * 0.5f, 800f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.2f);

            // Buttons.
            bool anyWaiting = Array.Exists(_slots, s => s.State == CoachState.Waiting);
            Rect rematch = new Rect(w * 0.5f - 330f, 60f, 320f, 56f), back = new Rect(w * 0.5f + 10f, 60f, 320f, 56f);
            Button(rematch, anyWaiting ? RematchLabel.Split('·')[0].Trim() + " (AI STILL WORKING)" : RematchLabel, NeonPalette.Bright, Rematch);
            DrawSeriesCoachBanner(w);
            Button(back, "BACK TO MATCH  ·  ESC", NeonPalette.TextDim, CloseCoach);
            if (_link != null && !_link.Running && _link.Problem != null)
                _canvas.Text(_link.Problem.ToUpperInvariant(), new Vector2(w * 0.5f, 42f), 9f, NeonPalette.Amber, TextAlign.Center, 0.4f);
            _canvas.Text("TAB SWITCH ROBOT  ·  TYPE A NOTE  ·  ENTER SEND TO AI  ·  SHIFT+ENTER NEW LINE  ·  " + (InSeries ? "NEXT ROUND MOVES TO THE NEXT ARENA" : "REMATCH REPLAYS THE SAME SEED"), new Vector2(w * 0.5f, 24f), 9f, NeonPalette.TextDim, TextAlign.Center, 0.1f);
        }

        private void Button(Rect r, string label, Color c, Action action)
        {
            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(c, 0.06f));
            _canvas.Rect(r.min, r.max, 1.6f, NeonPalette.WithAlpha(c, 0.8f), 0.6f);
            _canvas.Text(label, new Vector2(r.center.x, r.center.y - 6f), 12f, c, TextAlign.Center, 0.6f);
            _coachHits.Add((r, action));
        }

        private void DrawCoachColumn(int side, Rect r)
        {
            CoachSlot s = _slots[side];
            Color team = NeonPalette.Teams[side];
            bool focused = _coachSide == side;
            BotRecord bot = Library.Bots[_botPicked[side]];
            _coachHits.Add((r, () => _coachSide = side));

            _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.PanelFill, focused ? 0.45f : 0.25f));
            _canvas.Rect(r.min, r.max, focused ? 2.2f : 1.2f, NeonPalette.WithAlpha(team, focused ? 0.95f : 0.35f), focused ? 1f : 0.3f);

            float x0 = r.xMin + 24f, top = r.yMax;
            _canvas.Text(side == 0 ? "CYAN" : "MAGENTA", new Vector2(x0, top - 34f), 12f, team, TextAlign.Left, 0.6f);
            _canvas.Text(bot.Name.ToUpperInvariant(), new Vector2(x0 + 110f, top - 36f), 18f, team, TextAlign.Left, focused ? 1f : 0.5f);
            _canvas.Text(bot.IsSample ? "BUILT-IN SAMPLE" : $"AI-WRITTEN  ·  {bot.Notes.Count} NOTE{(bot.Notes.Count == 1 ? "" : "S")}", new Vector2(r.xMax - 24f, top - 34f), 9f, NeonPalette.TextDim, TextAlign.Right, 0.2f);

            if (_match != null)
            {
                Robot rb = _match.Robots[side];
                string line = $"LAST MATCH: INTEGRITY {rb.Integrity * 100f:0}%  ·  ENERGY {rb.Energy:0}" + (rb.BudgetOverruns > 0 ? $"  ·  {rb.BudgetOverruns} TICKS OVER BUDGET" : "");
                _canvas.Text(line, new Vector2(x0, top - 62f), 9f, rb.BudgetOverruns > 0 ? NeonPalette.Amber : NeonPalette.Text, TextAlign.Left, 0.2f);
            }

            DrawVersionChips(side, bot, new Vector2(r.xMax - 24f, top - 64f));
            if (Library.ParentOf(bot) != null)
            {
                Rect diff = new Rect(r.xMax - 300f, r.yMin + 12f, 280f, 32f);
                _canvas.FillRect(diff.min, diff.max, NeonPalette.WithAlpha(team, 0.05f));
                _canvas.Rect(diff.min, diff.max, 1.3f, NeonPalette.WithAlpha(team, focused ? 0.8f : 0.4f), 0.4f);
                _canvas.Text("VIEW CODE CHANGES  ·  F2", new Vector2(diff.center.x, diff.center.y - 5f), 10f, NeonPalette.WithAlpha(team, focused ? 1f : 0.6f), TextAlign.Center, 0.4f);
                _coachHits.Insert(0, (diff, () => { _coachSide = side; OpenDiff(side); }));
            }

            // Note box.
            Rect box = new Rect(r.xMin + 20f, r.yMax - 344f, r.width - 40f, 240f);
            bool editing = s.State != CoachState.Waiting;
            _canvas.FillRect(box.min, box.max, NeonPalette.WithAlpha(NeonPalette.Background, 0.7f));
            _canvas.Rect(box.min, box.max, focused && editing ? 1.6f : 1f, NeonPalette.WithAlpha(team, focused && editing ? 0.7f : 0.25f), 0.3f);
            _canvas.Text("YOUR NOTE FOR THE AI", new Vector2(box.xMin + 10f, box.yMax + 8f), 8f, NeonPalette.TextDim, TextAlign.Left, 0.1f);

            string text = s.State == CoachState.Waiting ? s.SentNote : s.Note.ToString();
            bool caret = focused && editing && (Time.unscaledTime * 2f) % 2f < 1f;
            if (string.IsNullOrEmpty(text) && !(focused && editing))
                DrawLeftWrapped("CLICK HERE OR PRESS TAB, THEN TYPE", new Vector2(box.xMin + 12f, box.yMax - 24f), box.width - 24f, 11f, NeonPalette.WithAlpha(NeonPalette.TextDim, 0.6f), 8);
            else if (string.IsNullOrEmpty(text))
                DrawLeftWrapped("E.G. KEEP YOUR FRONT ARMOR TOWARD THE ENEMY AND STOP CHASING PICKUPS UNDER FIRE" + (caret ? "|" : ""), new Vector2(box.xMin + 12f, box.yMax - 24f), box.width - 24f, 11f, NeonPalette.WithAlpha(NeonPalette.TextDim, 0.6f), 8);
            else
                DrawLeftWrapped(text + (caret ? "|" : ""), new Vector2(box.xMin + 12f, box.yMax - 24f), box.width - 24f, 11f, s.State == CoachState.Waiting ? NeonPalette.TextDim : NeonPalette.Bright, 11);
            _canvas.Text($"{(s.State == CoachState.Waiting ? s.SentNote.Length : s.Note.Length)}/{MaxNoteChars}", new Vector2(box.xMax - 8f, box.yMin + 8f), 7f, NeonPalette.TextDim, TextAlign.Right, 0.1f);

            // Status / result area under the box.
            float y = box.yMin - 30f;
            switch (s.State)
            {
                case CoachState.Editing:
                    if (focused)
                    {
                        Rect send = new Rect(r.xMin + 20f, y - 26f, 260f, 38f);
                        Button(send, "SEND TO AI  ·  ENTER", team, () => { if (_slots[side].State == CoachState.Editing) SendNote(side); });
                        // Through the server the model is the server's (as online), whatever this machine would have picked.
                        bool viaServer = _link != null && _link.UsingServer;
                        string model = viaServer ? Coachbots.Net.OnlineCoaching.Model : coachModel, effort = viaServer ? Coachbots.Net.OnlineCoaching.Effort : coachEffort;
                        _canvas.Text($"MODEL {model.ToUpperInvariant()}  ·  EFFORT {effort.ToUpperInvariant()}", new Vector2(r.xMin + 300f, y - 12f), 8f, NeonPalette.TextDim, TextAlign.Left, 0.1f);
                    }
                    if (bot.Changes != null) DrawChanges("WHAT THE AI CHANGED LAST TIME", bot.Changes, r, y - 60f, NeonPalette.TextDim, Library.ParentOf(bot) != null);
                    break;

                case CoachState.Waiting:
                {
                    float t = Time.unscaledTime - s.StartedAt;
                    DrawSpinner(new Vector2(r.xMin + 44f, y - 6f), team);
                    _canvas.Text($"{s.Progress.ToUpperInvariant()}...", new Vector2(r.xMin + 76f, y - 12f), 12f, team, TextAlign.Left, 0.6f);
                    _canvas.Text($"{t:0}S", new Vector2(r.xMax - 24f, y - 12f), 12f, NeonPalette.TextDim, TextAlign.Right, 0.2f);
                    _canvas.Text("USUALLY TAKES ONE TO THREE MINUTES. YOU CAN COACH THE OTHER ROBOT MEANWHILE.", new Vector2(r.xMin + 24f, y - 46f), 8f, NeonPalette.TextDim, TextAlign.Left, 0.1f);
                    break;
                }

                case CoachState.Done:
                    _canvas.Text($"NEW VERSION READY: {s.Result.Name.ToUpperInvariant()}", new Vector2(r.xMin + 24f, y - 12f), 13f, team, TextAlign.Left, 0.9f);
                    _canvas.Text($"{s.FinishedAt - s.StartedAt:0}S  ·  {s.TokensIn / 1000f:0.0}K TOKENS IN  ·  {s.TokensOut / 1000f:0.0}K OUT", new Vector2(r.xMax - 24f, y - 12f), 8f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
                    DrawChanges("WHAT THE AI CHANGED", s.Changes ?? "(No change list came back.)", r, y - 46f, NeonPalette.Text, Library.ParentOf(bot) != null);
                    break;

                case CoachState.Failed:
                    _canvas.Text("NO NEW VERSION", new Vector2(r.xMin + 24f, y - 12f), 13f, NeonPalette.Red, TextAlign.Left, 0.9f);
                    float ey = DrawLeftWrapped((s.Error ?? "").ToUpperInvariant(), new Vector2(r.xMin + 24f, y - 40f), r.width - 48f, 9f, NeonPalette.Amber, 4);
                    for (int i = 0; i < Math.Min(4, s.CompileErrors.Count); i++)
                        ey = DrawLeftWrapped(s.CompileErrors[i].ToUpperInvariant(), new Vector2(r.xMin + 24f, ey), r.width - 48f, 8f, NeonPalette.TextDim, 2);
                    _canvas.Text("EDIT THE NOTE AND PRESS ENTER TO TRY AGAIN", new Vector2(r.xMin + 24f, r.yMin + 16f), 8f, NeonPalette.TextDim, TextAlign.Left, 0.1f);
                    break;
            }
        }

        /// <summary>
        /// Every version of this bot line as clickable chips; clicking one fields that version on this side
        /// (roll back, or forward again). The current one is highlighted.
        /// </summary>
        private void DrawVersionChips(int side, BotRecord current, Vector2 topRight)
        {
            List<BotRecord> versions = Library.VersionsOf(current.BaseName);
            if (versions.Count < 2) return;
            Color team = NeonPalette.Teams[side];
            float x = topRight.x;
            const float chipW = 46f, chipH = 20f;
            int shown = 0;
            for (int i = versions.Count - 1; i >= 0 && shown < 5; i--, shown++)
            {
                BotRecord v = versions[i];
                bool cur = v == current;
                Rect chip = new Rect(x - chipW, topRight.y - chipH * 0.5f, chipW, chipH);
                _canvas.FillRect(chip.min, chip.max, NeonPalette.WithAlpha(team, cur ? 0.18f : 0.03f));
                _canvas.Rect(chip.min, chip.max, cur ? 1.6f : 1f, NeonPalette.WithAlpha(team, cur ? 0.95f : 0.35f), cur ? 0.7f : 0.1f);
                _canvas.Text(v.IsSample ? "V1" : $"V{v.Version}", new Vector2(chip.center.x, chip.yMin + 6f), 8f, NeonPalette.WithAlpha(team, cur ? 1f : 0.6f), TextAlign.Center, cur ? 0.6f : 0.1f);
                BotRecord pick = v;
                _coachHits.Insert(0, (chip, () => PickVersion(side, pick)));
                x -= chipW + 6f;
            }
            _canvas.Text("VERSIONS", new Vector2(x - 4f, topRight.y - 4f), 7.5f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
        }

        private void PickVersion(int side, BotRecord v)
        {
            int idx = Library.IndexOf(v);
            if (idx < 0 || _slots[side].State == CoachState.Waiting) return;
            _botPicked[side] = idx;
            _botSel[side] = idx + 1;
            _coachSide = side;
        }

        private void DrawChanges(string title, string changes, Rect r, float y, Color color, bool roomForButton)
        {
            // Leave room for the "view code changes" button along the column's bottom edge.
            float floor = r.yMin + (roomForButton ? 56f : 20f);
            _canvas.Text(title, new Vector2(r.xMin + 24f, y), 8f, NeonPalette.TextDim, TextAlign.Left, 0.1f);
            y -= 22f;
            foreach (string raw in changes.Replace("\r", "").Split('\n'))
            {
                string line = raw.Trim().TrimStart('-', '*', '•').Trim();
                if (line.Length == 0) continue;
                if (y - 32f < floor) break; // an item can wrap to three lines
                _canvas.Text("·", new Vector2(r.xMin + 26f, y), 10f, color, TextAlign.Left, 0.3f);
                y = DrawLeftWrapped(line.ToUpperInvariant(), new Vector2(r.xMin + 42f, y), r.width - 70f, 9f, color, 3) - 6f;
            }
        }

        private void DrawSpinner(Vector2 c, Color color)
        {
            float a = Time.unscaledTime * 360f;
            for (int i = 0; i < 8; i++)
            {
                Vector2 d = NeonCanvas.Dir(a - i * 40f);
                _canvas.Line(c + d * 8f, c + d * 14f, 2f, NeonPalette.WithAlpha(color, 1f - i * 0.12f), 0.8f);
            }
        }

        /// <summary>Left-aligned wrapped text growing downward; honors newlines. Returns the baseline below the last line.</summary>
        private float DrawLeftWrapped(string text, Vector2 topBaseline, float maxWidth, float height, Color color, int maxLines)
        {
            var lines = new List<string>();
            foreach (string para in text.Replace("\r", "").Split('\n'))
            {
                string line = "";
                foreach (string word in para.Split(' '))
                {
                    string attempt = line.Length == 0 ? word : line + " " + word;
                    if (StrokeFont.Measure(attempt, height) > maxWidth && line.Length > 0) { lines.Add(line); line = word; }
                    else line = attempt;
                }
                lines.Add(line);
            }
            int start = Math.Max(0, lines.Count - maxLines); // when typing past the box, keep the newest lines visible
            float y = topBaseline.y;
            for (int i = start; i < lines.Count; i++)
            {
                _canvas.Text(lines[i].ToUpperInvariant(), new Vector2(topBaseline.x, y), height, color, TextAlign.Left, 0.25f);
                y -= height * 1.75f;
            }
            return y;
        }
    }
}
