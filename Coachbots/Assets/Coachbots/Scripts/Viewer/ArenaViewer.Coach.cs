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
            if (_inSetup && !_tutOn && _screen == NetScreen.None) SaveSetup();
            _link?.Dispose();
            _link = null;
            SdfFont.MinHeight = 0f; // SALVO and Punch! set their own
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
            if (_menuOpen) return;
            if (KeysQuiet) { _keysQuietUntil = Time.unscaledTime + 1.2f; return; }
            if (SetupTextInput(ch)) { TypeSound(ch); return; }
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
                if ((k.leftCtrlKey.isPressed || k.rightCtrlKey.isPressed) && k.xKey.wasPressedThisFrame) CancelLocalRewrite(_coachSide);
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

        private string RematchLabel => !InSeries || !_roundRecorded ? "REMATCH" : SeriesDecided ? "NEW SERIES" : $"ROUND {_seriesRound + 1}";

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

        /// <summary>Stops a rewrite that's running; the note goes back in its box.</summary>
        private void CancelLocalRewrite(int side)
        {
            CoachSlot s = _slots[side];
            if (s.State != CoachState.Waiting) return;
            _link?.Cancel(s.RequestId);
            s.RequestId = null;
            s.State = CoachState.Editing;
            if (s.Note.Length == 0) s.Note.Append(s.SentNote);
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
                SaveSetup();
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

            BackButton(_coachHits, "BACK TO THE MATCH  ·  ESC", CloseCoach);
            if (_match?.Result != null)
            {
                MatchResult res = _match.Result;
                Color rc = res.Winner < 0 ? NeonPalette.Text : NeonPalette.Teams[res.Winner];
                Tip(IconText(Icon.Trophy, res.Winner < 0 ? "DRAW" : WinnerName(res.Winner), new Vector2(w * 0.5f, 862f), 15f, rc, TextAlign.Center, 0.8f),
                    $"THE LAST MATCH, ON {_arenas[_arenaPicked].Name}:\n{res.Reason}");
            }

            // Two columns at a time; with 3-4 robots, Tab (or the robots up here) pages to the pair holding the robot being coached.
            int first = (_coachSide / 2) * 2;
            DrawCoachColumn(first, new Rect(40f, 150f, 740f, 640f));
            if (first + 1 < CoachCount) DrawCoachColumn(first + 1, new Rect(820f, 150f, 740f, 640f));
            if (CoachCount > 2)
                for (int i = 0; i < CoachCount; i++)
                {
                    int side = i;
                    PutButton(_coachHits, new Rect(w * 0.5f + (i - CoachCount * 0.5f) * 56f + 3f, 798f, 50f, 34f), Icon.Robot, null, $"{Library.Bots[_botPicked[i]].Name.ToUpperInvariant()}  ·  TAB FOR THE NEXT",
                        NeonPalette.Teams[i], true, () => _coachSide = side, i == _coachSide);
                }

            bool anyWaiting = Array.Exists(_slots, s => s.State == CoachState.Waiting);
            string what = InSeries ? "THE NEXT ROUND, IN THE NEXT ARENA" : "THE SAME MATCH WITH THE BOTS AS THEY ARE NOW";
            PutButton(_coachHits, new Rect(w * 0.5f - 170f, 60f, 340f, 58f), InSeries ? Icon.Play : Icon.Retry, RematchLabel, what + "  ·  F5" + (anyWaiting ? "\nTHE AI IS STILL WRITING A NEW VERSION" : ""),
                anyWaiting ? NeonPalette.TextDim : NeonPalette.Bright, true, Rematch, false, 15f);
            DrawSeriesCoachBanner(w);
            if (_link != null && !_link.Running && _link.Problem != null)
                _canvas.Text(_link.Problem.ToUpperInvariant(), new Vector2(w * 0.5f, 34f), 9f, NeonPalette.Amber, TextAlign.Center, 0.4f);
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
            DrawIcon(side == HumanRobot ? Icon.Person : Icon.Robot, new Vector2(x0 + 12f, top - 32f), 13f, team, focused ? 0.9f : 0.4f);
            _canvas.Text(Fit(bot.Name.ToUpperInvariant(), 18f, r.width - 350f), new Vector2(x0 + 40f, top - 40f), 18f, team, TextAlign.Left, focused ? 1f : 0.5f);
            DrawVersionChips(side, bot, new Vector2(r.xMax - 20f, top - 32f));
            if (_match != null && _match.Robots[side].BudgetOverruns > 0)
            {
                var warn = new Rect(r.xMin + 20f, r.yMin + 12f, 48f, 34f);
                DrawIcon(Icon.Warning, warn.center, 12f, NeonPalette.Amber, 0.6f);
                Tip(warn, $"ITS CODE WAS TOO SLOW {_match.Robots[side].BudgetOverruns} TIMES LAST MATCH, AND IT STOOD STILL FOR A MOMENT EACH TIME");
            }
            if (Library.ParentOf(bot) != null)
                PutButton(_coachHits, new Rect(r.xMax - 80f, r.yMin + 12f, 60f, 36f), Icon.Code, null, "WHAT CHANGED IN ITS CODE  ·  F2" + (string.IsNullOrEmpty(bot.Changes) ? "" : "\n" + bot.Changes),
                    team, true, () => { _coachSide = side; OpenDiff(side); }, false, 13f, true);

            // Note box.
            Rect box = new Rect(r.xMin + 20f, r.yMax - 344f, r.width - 40f, 280f);
            bool editing = s.State != CoachState.Waiting;
            DrawNoteBox(box, editing ? s.Note.ToString() : s.SentNote, focused && editing, !editing, team, MaxNoteChars, 13);

            // Status / result area under the box.
            float y = box.yMin - 30f;
            switch (s.State)
            {
                case CoachState.Editing:
                    if (focused)
                    {
                        // Through the server the model is the server's (as online), whatever this machine would have picked.
                        bool viaServer = _link != null && _link.UsingServer;
                        string model = viaServer ? Coachbots.Net.OnlineCoaching.Model : coachModel, effort = viaServer ? Coachbots.Net.OnlineCoaching.Effort : coachEffort;
                        PutButton(_coachHits, new Rect(r.xMin + 20f, y - 32f, 160f, 48f), Icon.Send, null, $"SEND THE NOTE TO THE AI  ·  ENTER\nIT TAKES A MINUTE OR TWO. {model}, {effort} EFFORT", team, true,
                            () => { if (_slots[side].State == CoachState.Editing) SendNote(side); }, false, 13f, true);
                    }
                    break;

                case CoachState.Waiting:
                {
                    float t = Time.unscaledTime - s.StartedAt;
                    DrawSpinner(new Vector2(r.xMin + 44f, y - 6f), team);
                    _canvas.Text($"{s.Progress.ToUpperInvariant()}...", new Vector2(r.xMin + 76f, y - 12f), 12f, team, TextAlign.Left, 0.6f);
                    _canvas.Text($"{t:0}S", new Vector2(r.xMax - 24f, y - 12f), 12f, NeonPalette.TextDim, TextAlign.Right, 0.2f);
                    PutButton(_coachHits, new Rect(r.xMin + 20f, y - 92f, 160f, 48f), Icon.Cross, null, "STOP IT  ·  CTRL+X", NeonPalette.Amber, true, () => CancelLocalRewrite(side), false, 13f, true);
                    break;
                }

                case CoachState.Done:
                    Tip(IconText(Icon.Check, Fit(s.Result.Name.ToUpperInvariant(), 13f, r.width - 120f), new Vector2(r.xMin + 24f, y - 6f), 13f, team, TextAlign.Left, 0.9f),
                        $"THE NEW VERSION IS READY, AND PICKED\n{s.FinishedAt - s.StartedAt:0} SECONDS, {s.TokensIn / 1000f:0.0}K TOKENS IN, {s.TokensOut / 1000f:0.0}K OUT");
                    float cy = y - 46f;
                    if (s.Result.SaveProblem != null)
                    {
                        _canvas.Text(Fit($"NOT SAVED: {s.Result.SaveProblem.ToUpperInvariant()}", 9f, r.width - 140f), new Vector2(r.xMin + 24f, y - 44f), 9f, NeonPalette.Amber, TextAlign.Left, 0.4f);
                        PutButton(_coachHits, new Rect(r.xMax - 80f, y - 56f, 60f, 36f), Icon.Save, null, "TRY SAVING IT AGAIN. UNSAVED, IT'S GONE WHEN YOU CLOSE THE GAME", NeonPalette.Amber, true, () => Library.RetrySave(s.Result), false, 13f, true);
                        cy -= 32f;
                    }
                    DrawChanges(s.Changes, r, cy, NeonPalette.Text, Library.ParentOf(bot) != null);
                    break;

                case CoachState.Failed:
                    DrawIcon(Icon.Cross, new Vector2(r.xMin + 36f, y - 6f), 11f, NeonPalette.Red, 0.9f);
                    Tip(new Rect(r.xMin + 20f, y - 24f, 34f, 36f), "NO NEW VERSION. CHANGE THE NOTE AND PRESS ENTER TO TRY AGAIN");
                    float ey = DrawLeftWrapped((s.Error ?? "").ToUpperInvariant(), new Vector2(r.xMin + 64f, y - 12f), r.width - 90f, 9f, NeonPalette.Amber, 4);
                    for (int i = 0; i < Math.Min(2, s.CompileErrors.Count); i++)
                        ey = DrawLeftWrapped(s.CompileErrors[i].ToUpperInvariant(), new Vector2(r.xMin + 64f, ey), r.width - 90f, 8f, NeonPalette.TextDim, 2);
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
                Tip(chip, cur ? "THE VERSION THAT FIGHTS" : "FIGHT WITH THIS VERSION");
                x -= chipW + 6f;
            }
        }

        private void PickVersion(int side, BotRecord v)
        {
            int idx = Library.IndexOf(v);
            if (idx < 0 || _slots[side].State == CoachState.Waiting) return;
            _botPicked[side] = idx;
            _botSel[side] = idx + 1;
            _coachSide = side;
        }

        /// <summary>The box a note is typed in. Empty, it shows a pencil; its tip says what it's for.</summary>
        private void DrawNoteBox(Rect box, string text, bool typing, bool sent, Color team, int most, int lines)
        {
            _canvas.FillRect(box.min, box.max, NeonPalette.WithAlpha(NeonPalette.Background, 0.7f));
            _canvas.Rect(box.min, box.max, typing ? 1.6f : 1f, NeonPalette.WithAlpha(team, typing ? 0.7f : 0.25f), 0.3f);
            Tip(box, "TELL THE AI WHAT TO CHANGE, IN PLAIN WORDS. IT REWRITES THE ROBOT'S CODE\nLIKE: KEEP YOUR FRONT ARMOR TOWARD THE ENEMY AND STOP CHASING PICKUPS UNDER FIRE");
            text = text ?? "";
            if (text.Length == 0) DrawIcon(Icon.Pencil, box.center, 26f, NeonPalette.WithAlpha(team, typing ? 0.55f : 0.3f), 0.3f);
            bool caret = typing && (Time.unscaledTime * 2f) % 2f < 1f;
            DrawLeftWrapped(text + (caret ? "|" : ""), new Vector2(box.xMin + 14f, box.yMax - 26f), box.width - 28f, 11f, sent ? NeonPalette.TextDim : NeonPalette.Bright, lines);
            if (text.Length > most * 3 / 4) _canvas.Text($"{text.Length}/{most}", new Vector2(box.xMax - 8f, box.yMin + 8f), 7f, NeonPalette.TextDim, TextAlign.Right, 0.1f);
        }

        private void DrawChanges(string changes, Rect r, float y, Color color, bool roomForButton)
        {
            if (string.IsNullOrEmpty(changes)) return;
            // Leave room for the code button along the column's bottom edge.
            float floor = r.yMin + (roomForButton ? 56f : 20f);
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
