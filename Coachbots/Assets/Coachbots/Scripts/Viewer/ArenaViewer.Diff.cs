using System;
using System.Collections.Generic;
using Coachbots.Sim;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Side-by-side code changes between a coached version and the version it came from.
    /// Removed lines are red on the left, added lines green on the right; long unchanged runs fold away.
    /// Keys: Up/Down or wheel scroll, PgUp/PgDn page, N/P next/previous change, Home/End, F2 or Esc close.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private enum DiffKind { Same, Removed, Added, Changed, Fold }

        private struct DiffRow
        {
            public DiffKind Kind;
            public int LeftNo, RightNo;     // 1-based, 0 = no line on that side
            public string Left, Right;
            public int Folded;              // for Fold rows: how many unchanged lines are hidden
            public bool More;               // the rest of a long line, carried over from the row above
        }

        private const int DiffContext = 3;
        private static float DiffTextHeight => StrokeFont.Size(9f);
        private static float DiffRowHeight => DiffTextHeight * 1.75f;
        private float DiffColumnWidth => (_cfg.ArenaWidth - 100f) * 0.5f;
        private const float DiffGutter = 46f;

        private bool _diffOpen;
        /// <summary>The comparison, one row per line of code; <see cref="_diffRows"/> is the same with long lines broken to fit.</summary>
        private readonly List<DiffRow> _diffLines = new List<DiffRow>();
        private float _diffWrappedAt;
        private readonly List<DiffRow> _diffRows = new List<DiffRow>();
        private int _diffScroll;
        private string _diffTitle = "";
        private string _diffStatus;
        private int _diffAdded, _diffRemoved;
        private int _diffSide;

        /// <summary>Opens the code changes for the bot on this side, if it has an earlier version.</summary>
        private void OpenDiff(int side)
        {
            BotRecord bot = Library.Bots[_botPicked[side]];
            BotRecord parent = Library.ParentOf(bot);
            if (parent == null) return;
            _diffOpen = true;
            _diffSide = side;
            _diffScroll = 0;
            _diffRows.Clear();
            _diffTitle = $"{parent.Name.ToUpperInvariant()}  →  {bot.Name.ToUpperInvariant()}";
            if (parent.Source != null) { BuildDiff(parent.Source, bot.Source ?? ""); return; }

            // Samples are compiled into the game; their source comes from the coach helper.
            _diffStatus = "READING THE OLD CODE...";
            Link.Send(new CoachHostRequest { op = "sample", name = parent.BaseName }, reply =>
            {
                if (!reply.ok || string.IsNullOrEmpty(reply.code)) { _diffStatus = "COULDN'T READ THE OLD CODE: " + (reply.error ?? "NO REPLY").ToUpperInvariant(); return; }
                parent.Source = reply.code;
                if (_diffOpen) BuildDiff(parent.Source, bot.Source ?? "");
            });
        }

        private void CloseDiff() => _diffOpen = false;

        private void BuildDiff(string oldText, string newText)
        {
            _diffStatus = null;
            _diffLines.Clear();
            string[] a = LineDiff.Lines(oldText), b = LineDiff.Lines(newText);
            var raw = new List<DiffRow>();
            Align(a, b, raw);

            // Pair each run of removed lines with the added lines that follow it, side by side.
            var paired = new List<DiffRow>();
            for (int i = 0; i < raw.Count;)
            {
                if (raw[i].Kind != DiffKind.Removed && raw[i].Kind != DiffKind.Added) { paired.Add(raw[i]); i++; continue; }
                var rem = new List<DiffRow>(); var add = new List<DiffRow>();
                while (i < raw.Count && (raw[i].Kind == DiffKind.Removed || raw[i].Kind == DiffKind.Added))
                {
                    (raw[i].Kind == DiffKind.Removed ? rem : add).Add(raw[i]);
                    i++;
                }
                for (int k = 0; k < Math.Max(rem.Count, add.Count); k++)
                {
                    var row = new DiffRow();
                    if (k < rem.Count) { row.LeftNo = rem[k].LeftNo; row.Left = rem[k].Left; }
                    if (k < add.Count) { row.RightNo = add[k].RightNo; row.Right = add[k].Right; }
                    row.Kind = k < rem.Count && k < add.Count ? DiffKind.Changed : k < rem.Count ? DiffKind.Removed : DiffKind.Added;
                    paired.Add(row);
                }
            }

            _diffAdded = _diffRemoved = 0;
            foreach (DiffRow r in paired)
            {
                if (r.RightNo > 0 && r.Kind != DiffKind.Same) _diffAdded++;
                if (r.LeftNo > 0 && r.Kind != DiffKind.Same) _diffRemoved++;
            }

            // Fold long unchanged runs, keeping a few lines of context around each change.
            var keep = new bool[paired.Count];
            for (int i = 0; i < paired.Count; i++)
            {
                if (paired[i].Kind == DiffKind.Same) continue;
                for (int k = Math.Max(0, i - DiffContext); k <= Math.Min(paired.Count - 1, i + DiffContext); k++) keep[k] = true;
            }
            for (int i = 0; i < paired.Count;)
            {
                if (keep[i]) { _diffLines.Add(paired[i]); i++; continue; }
                int start = i;
                while (i < paired.Count && !keep[i]) i++;
                _diffLines.Add(new DiffRow { Kind = DiffKind.Fold, Folded = i - start });
            }
            WrapDiff();
            if (_diffRows.Count == 0) _diffStatus = "NO CODE CHANGES.";
            JumpToChange(1, fromTop: true);
        }

        /// <summary>Breaks lines too long for their column over several rows, so nothing is cut off.</summary>
        private void WrapDiff()
        {
            _diffWrappedAt = DiffTextHeight;
            _diffRows.Clear();
            foreach (DiffRow line in _diffLines)
            {
                if (line.Kind == DiffKind.Fold) { _diffRows.Add(line); continue; }
                List<string> l = WrapCode(line.Left), r = WrapCode(line.Right);
                for (int i = 0; i < Math.Max(1, Math.Max(l.Count, r.Count)); i++)
                {
                    DiffRow row = line;
                    row.Left = i < l.Count ? l[i] : null;
                    row.Right = i < r.Count ? r[i] : null;
                    if (i > 0) { row.More = true; row.LeftNo = row.RightNo = 0; }
                    _diffRows.Add(row);
                }
            }
        }

        private List<string> WrapCode(string text)
        {
            var parts = new List<string>();
            if (text == null) return parts;
            string s = text.Replace("\t", "    ").TrimEnd();
            string indent = s.Substring(0, s.Length - s.TrimStart().Length) + "    ";
            float room = DiffColumnWidth - DiffGutter - 10f;
            while (SdfFont.Measure(s, DiffTextHeight, true) > room)
            {
                int fit = s.Length - 1;
                while (fit > 1 && SdfFont.Measure(s.Substring(0, fit), DiffTextHeight, true) > room) fit--;
                // Break at a space when there's one in the second half of the row.
                int cut = s.LastIndexOf(' ', fit);
                if (cut <= Math.Max(fit / 2, indent.Length)) cut = fit;
                parts.Add(s.Substring(0, cut).TrimEnd());
                string rest = s.Substring(cut).TrimStart();
                // An indent so deep that nothing would fit after it is dropped.
                s = indent.Length < fit / 2 ? indent + rest : rest;
            }
            parts.Add(s);
            return parts;
        }

        /// <summary>Turns the line diff into display rows (removed and added runs still separate).</summary>
        private static void Align(string[] a, string[] b, List<DiffRow> rows)
        {
            foreach (LineDiff.Op op in LineDiff.Compute(a, b))
            {
                var row = new DiffRow
                {
                    Kind = op.Kind == LineDiff.Kind.Same ? DiffKind.Same : op.Kind == LineDiff.Kind.Added ? DiffKind.Added : DiffKind.Removed,
                };
                if (op.Old >= 0) { row.LeftNo = op.Old + 1; row.Left = a[op.Old]; }
                if (op.New >= 0) { row.RightNo = op.New + 1; row.Right = b[op.New]; }
                rows.Add(row);
            }
        }

        // ------------------------------------------------------------ input

        private int DiffVisibleRows => Mathf.Max(1, Mathf.FloorToInt((_cfg.ArenaHeight - 190f) / DiffRowHeight));

        private void UpdateDiff()
        {
            if (_diffWrappedAt != DiffTextHeight && _diffLines.Count > 0) WrapDiff(); // the window changed size
            Keyboard k = Keyboard.current;
            int page = DiffVisibleRows - 3;
            if (k != null)
            {
                if (k.escapeKey.wasPressedThisFrame || k.f2Key.wasPressedThisFrame) { CloseDiff(); return; }
                if (k.downArrowKey.wasPressedThisFrame) _diffScroll++;
                if (k.upArrowKey.wasPressedThisFrame) _diffScroll--;
                if (k.pageDownKey.wasPressedThisFrame || k.spaceKey.wasPressedThisFrame) _diffScroll += page;
                if (k.pageUpKey.wasPressedThisFrame) _diffScroll -= page;
                if (k.homeKey.wasPressedThisFrame) _diffScroll = 0;
                if (k.endKey.wasPressedThisFrame) _diffScroll = int.MaxValue / 2;
                if (k.nKey.wasPressedThisFrame) JumpToChange(1);
                if (k.pKey.wasPressedThisFrame) JumpToChange(-1);
            }
            Mouse m = Mouse.current;
            if (m != null)
            {
                float wheel = m.scroll.ReadValue().y;
                if (wheel != 0f) _diffScroll -= Math.Sign(wheel) * 3;
                if (m.leftButton.wasPressedThisFrame)
                {
                    Vector2 world = _cam.ScreenToWorldPoint(m.position.ReadValue());
                    foreach ((Rect rect, Action action) in _coachHits)
                        if (rect.Contains(world)) { action(); break; }
                }
            }
            _diffScroll = Mathf.Clamp(_diffScroll, 0, Mathf.Max(0, _diffRows.Count - DiffVisibleRows));
        }

        /// <summary>Scrolls so the next (or previous) block of changes sits near the top.</summary>
        private void JumpToChange(int dir, bool fromTop = false)
        {
            int anchor = _diffScroll + 3;
            int i = fromTop ? 0 : anchor + dir;
            // Skip the rest of the block we're in.
            while (!fromTop && i >= 0 && i < _diffRows.Count && IsChange(i) && IsChange(i - dir)) i += dir;
            for (; i >= 0 && i < _diffRows.Count; i += dir)
            {
                if (!IsChange(i)) continue;
                while (dir < 0 && i > 0 && IsChange(i - 1)) i--; // land on a block's first line
                _diffScroll = Mathf.Max(0, i - 3);
                return;
            }
        }

        private bool IsChange(int i) => i >= 0 && i < _diffRows.Count && _diffRows[i].Kind != DiffKind.Same && _diffRows[i].Kind != DiffKind.Fold;

        // ------------------------------------------------------------ drawing

        private void DrawDiff()
        {
            _coachHits.Clear();
            float w = _cfg.ArenaWidth, h = _cfg.ArenaHeight;
            Color team = NeonPalette.Teams[_diffSide];
            _canvas.Rect(Vector2.zero, new Vector2(w, h), 2.5f, NeonPalette.Border, 1f);

            _canvas.Text(_diffTitle, new Vector2(96f, h - 45f), 13f, team, TextAlign.Left, 0.7f);
            if (_diffStatus == null)
            {
                _canvas.Text($"+{_diffAdded}", new Vector2(w - 260f, h - 45f), 13f, NeonPalette.Energy, TextAlign.Right, 0.7f);
                _canvas.Text($"-{_diffRemoved}", new Vector2(w - 190f, h - 45f), 13f, NeonPalette.Red, TextAlign.Right, 0.7f);
                Tip(new Rect(w - 330f, h - 60f, 150f, 42f), "LINES ADDED AND TAKEN OUT");
                PutButton(_coachHits, new Rect(w - 158f, h - 60f, 56f, 42f), Icon.Left, null, "THE CHANGE BEFORE  ·  P", team, true, () => JumpToChange(-1));
                PutButton(_coachHits, new Rect(w - 96f, h - 60f, 56f, 42f), Icon.Right, null, "THE NEXT CHANGE  ·  N", team, true, () => JumpToChange(1));
            }

            float colW = DiffColumnWidth;
            Rect left = new Rect(40f, 60f, colW, h - 134f), right = new Rect(60f + colW, 60f, colW, h - 134f);
            foreach (Rect r in new[] { left, right })
            {
                _canvas.FillRect(r.min, r.max, NeonPalette.WithAlpha(NeonPalette.Background, 0.75f));
                _canvas.Rect(r.min, r.max, 1.2f, NeonPalette.WithAlpha(team, 0.35f), 0.3f);
            }

            if (_diffStatus != null)
            {
                _canvas.Text(_diffStatus, new Vector2(w * 0.5f, h * 0.5f), 12f, NeonPalette.TextDim, TextAlign.Center, 0.3f);
            }
            else
            {
                int rows = DiffVisibleRows;
                float y = left.yMax - DiffRowHeight;
                for (int i = _diffScroll; i < _diffRows.Count && i < _diffScroll + rows; i++, y -= DiffRowHeight)
                {
                    DiffRow row = _diffRows[i];
                    if (row.Kind == DiffKind.Fold)
                    {
                        string fold = $"···  {row.Folded}  ···";
                        _canvas.Text(fold, new Vector2(left.center.x, y), DiffTextHeight, NeonPalette.WithAlpha(NeonPalette.TextDim, 0.6f), TextAlign.Center, 0.1f);
                        _canvas.Text(fold, new Vector2(right.center.x, y), DiffTextHeight, NeonPalette.WithAlpha(NeonPalette.TextDim, 0.6f), TextAlign.Center, 0.1f);
                        continue;
                    }
                    Color lc = row.Kind == DiffKind.Same ? NeonPalette.TextDim : NeonPalette.Red;
                    Color rc = row.Kind == DiffKind.Same ? NeonPalette.TextDim : NeonPalette.Energy;
                    DrawCodeLine(left, y, row.LeftNo, row.Left, lc, row.Kind != DiffKind.Same);
                    DrawCodeLine(right, y, row.RightNo, row.Right, rc, row.Kind != DiffKind.Same);
                }

                // Scroll bar.
                if (_diffRows.Count > rows)
                {
                    float frac = (float)rows / _diffRows.Count, pos = (float)_diffScroll / _diffRows.Count;
                    float bx = right.xMax + 8f, top = right.yMax, len = right.height;
                    _canvas.Line(new Vector2(bx, right.yMin), new Vector2(bx, top), 1f, NeonPalette.GridMajor, 0f);
                    _canvas.Line(new Vector2(bx, top - pos * len), new Vector2(bx, top - (pos + frac) * len), 3f, NeonPalette.WithAlpha(team, 0.7f), 0.4f);
                }
            }

            BackButton(_coachHits, "BACK  ·  ESC", CloseDiff);
        }

        private void DrawCodeLine(Rect col, float y, int lineNo, string text, Color color, bool highlight)
        {
            if (text == null) return;
            if (highlight)
                _canvas.FillRect(new Vector2(col.xMin + 2f, y - 4f), new Vector2(col.xMax - 2f, y + DiffRowHeight - 5f), NeonPalette.WithAlpha(color, 0.08f));
            if (lineNo > 0) _canvas.Text(lineNo.ToString(), new Vector2(col.xMin + DiffGutter - 10f, y), DiffTextHeight * 0.9f, NeonPalette.WithAlpha(NeonPalette.TextDim, 0.5f), TextAlign.Right, 0.05f);
            _canvas.KeepCase = true;
            _canvas.Text(text, new Vector2(col.xMin + DiffGutter, y), DiffTextHeight, color, TextAlign.Left, highlight ? 0.35f : 0.08f);
            _canvas.KeepCase = false;
        }
    }
}
