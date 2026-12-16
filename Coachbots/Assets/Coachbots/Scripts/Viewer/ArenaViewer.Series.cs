using System.Collections.Generic;
using Coachbots.Sim;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Series mode: best of 3, 5 or 7 (picked on the setup screen; 1 = a single match).
    /// Each round moves to the next arena and gets a fresh seed. After every round that doesn't
    /// settle the series, the coach screen opens for a coaching break.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private static readonly int[] SeriesFormats = { 1, 3, 5, 7 };

        private sealed class RoundResult
        {
            public int Round;
            public string Arena;
            public int Winner;          // -1 draw
            public string WinnerName;
            public string Reason;
            public float Seconds;
        }

        private int _seriesBestOf = 1;
        private int _seriesRound;
        private readonly int[] _seriesWins = new int[2];
        private int _seriesArenaStart;
        private int _seriesBaseSeed;
        private bool _roundRecorded;
        private bool _breakOpened;
        private readonly List<RoundResult> _seriesHistory = new List<RoundResult>();

        private bool InSeries => _seriesBestOf > 1 && _seriesRound > 0;
        private int WinsNeeded => _seriesBestOf / 2 + 1;
        private int SeriesWinner => _seriesWins[0] >= WinsNeeded ? 0 : _seriesWins[1] >= WinsNeeded ? 1 : -1;
        private bool SeriesDecided => InSeries && SeriesWinner >= 0;

        /// <summary>Start button on the setup screen: begins a single match or round 1 of a series.</summary>
        private void StartFromSetup()
        {
            _seriesRound = _seriesBestOf > 1 ? 1 : 0;
            _seriesWins[0] = _seriesWins[1] = 0;
            _seriesHistory.Clear();
            _seriesBaseSeed = seed;
            _roundRecorded = false;
            NewMatch(seed);
            _seriesArenaStart = _arenaPicked; // round 1's arena (picked or rolled); later rounds rotate from it
        }

        /// <summary>
        /// Called by NewMatch after picks are resolved. Keeps the robots fixed for the whole series,
        /// rotates the arena, and un-counts a round that's being replayed.
        /// </summary>
        private void ApplySeriesPicks(int[] keptBots)
        {
            if (!InSeries) return;
            if (_roundRecorded) UndoRound();
            _breakOpened = false;
            if (_seriesRound > 1)
            {
                _botPicked[0] = keptBots[0];
                _botPicked[1] = keptBots[1];
                _arenaPicked = (_seriesArenaStart + _seriesRound - 1) % _arenas.Count;
            }
        }

        private void NextRound()
        {
            if (!InSeries || !_roundRecorded || SeriesDecided) return;
            _seriesRound++;
            _roundRecorded = false;
            _coachOpen = false;
            _paused = false;
            NewMatch(_seriesBaseSeed + _seriesRound - 1);
        }

        private void RecordRound()
        {
            if (!InSeries || _roundRecorded || _match?.Result == null) return;
            MatchResult res = _match.Result;
            if (res.Winner >= 0) _seriesWins[res.Winner]++;
            _seriesHistory.Add(new RoundResult
            {
                Round = _seriesRound, Arena = _arenas[_arenaPicked].Name, Winner = res.Winner,
                WinnerName = res.Winner >= 0 ? _match.Robots[res.Winner].Name : null, Reason = res.Reason, Seconds = res.Seconds,
            });
            _roundRecorded = true;
        }

        private void UndoRound()
        {
            if (_seriesHistory.Count == 0) { _roundRecorded = false; return; }
            RoundResult last = _seriesHistory[_seriesHistory.Count - 1];
            if (last.Winner >= 0) _seriesWins[last.Winner]--;
            _seriesHistory.RemoveAt(_seriesHistory.Count - 1);
            _roundRecorded = false;
        }

        /// <summary>Per-frame series bookkeeping once a round is over: record it, then open the coaching break.</summary>
        private void UpdateSeries()
        {
            if (!InSeries || _match == null || !_match.IsOver) return;
            RecordRound();
            if (!SeriesDecided && !_breakOpened && _overSince >= 0f && Time.unscaledTime - _overSince > 3f)
            {
                _breakOpened = true;
                OpenCoach(_coachSide);
            }
        }

        private string NextArenaName => _arenas[(_seriesArenaStart + _seriesRound) % _arenas.Count].Name;

        private static string FormatName(int bestOf) => bestOf <= 1 ? "SINGLE MATCH" : $"BEST OF {bestOf}";

        private string SeriesScore => $"{_seriesWins[0]} - {_seriesWins[1]}";

        /// <summary>Short tag for the HUD's top strip.</summary>
        private string SeriesTag => InSeries ? $"  ·  R{_seriesRound} BO{_seriesBestOf}  {SeriesScore}" : "";

        // ------------------------------------------------------------ drawing

        /// <summary>Extra lines on the match-over card. Returns how much taller the card needs to be.</summary>
        private float SeriesCardExtra => InSeries ? (SeriesDecided ? 46f : 22f) : 0f;

        private void DrawSeriesCard(Vector2 center, float y)
        {
            if (!InSeries) return;
            if (SeriesDecided)
            {
                int wsd = SeriesWinner;
                Color c = NeonPalette.Teams[wsd];
                _canvas.Text($"{_match.Robots[wsd].Name.ToUpperInvariant()} WINS THE SERIES  {SeriesScore}", center + new Vector2(0f, y), 15f, c, TextAlign.Center, 1f);
                _canvas.Text("ENTER OR ESC: BACK TO SETUP FOR A NEW SERIES", center + new Vector2(0f, y - 22f), 8.5f, NeonPalette.TextDim, TextAlign.Center, 0.2f);
            }
            else
            {
                _canvas.Text($"SERIES {SeriesScore}  ·  FIRST TO {WinsNeeded}  ·  NEXT: ROUND {_seriesRound + 1} ON {NextArenaName.ToUpperInvariant()}", center + new Vector2(0f, y), 9.5f, NeonPalette.Bright, TextAlign.Center, 0.4f);
            }
        }

        /// <summary>The series banner on the coach screen.</summary>
        private void DrawSeriesCoachBanner(float w)
        {
            if (!InSeries) return;
            Color c0 = NeonPalette.Teams[0], c1 = NeonPalette.Teams[1];
            _canvas.Text($"{FormatName(_seriesBestOf)}  ·  FIRST TO {WinsNeeded}", new Vector2(60f, 852f), 10f, NeonPalette.TextDim, TextAlign.Left, 0.2f);
            _canvas.Text(_seriesWins[0].ToString(), new Vector2(w * 0.5f - 190f, 848f), 26f, c0, TextAlign.Right, 1f);
            _canvas.Text(_seriesWins[1].ToString(), new Vector2(w * 0.5f + 190f, 848f), 26f, c1, TextAlign.Left, 1f);

            // Round history, oldest first.
            float x = 60f;
            foreach (RoundResult r in _seriesHistory)
            {
                Color c = r.Winner < 0 ? NeonPalette.TextDim : NeonPalette.Teams[r.Winner];
                string who = r.Winner < 0 ? "DRAW" : r.WinnerName.ToUpperInvariant();
                _canvas.Text($"R{r.Round} {r.Arena.ToUpperInvariant()}: {who}", new Vector2(x, 128f), 8f, NeonPalette.WithAlpha(c, 0.8f), TextAlign.Left, 0.2f);
                x += 250f;
            }
        }

        private void DrawFormatToggle(Rect toggle, bool focused)
        {
            Color c = _seriesBestOf > 1 ? NeonPalette.Spark : NeonPalette.Text;
            _canvas.Rect(toggle.min, toggle.max, focused ? 1.8f : 1f, NeonPalette.WithAlpha(c, focused ? 0.9f : 0.35f), focused ? 0.8f : 0.2f);
            string extra = _seriesBestOf > 1 ? "  ·  ARENAS ROTATE" : "";
            _canvas.Text($"FORMAT:  {FormatName(_seriesBestOf)}{extra}", new Vector2(toggle.center.x, toggle.yMin + 8f), 10f, c, TextAlign.Center, focused ? 0.8f : 0.3f);
        }

        private void CycleFormat(int delta)
        {
            if (RobotCount != 2) { _seriesBestOf = 1; return; } // series are one-on-one only
            int i = System.Array.IndexOf(SeriesFormats, _seriesBestOf);
            _seriesBestOf = SeriesFormats[Wrap(i + delta, SeriesFormats.Length)];
        }
    }
}
