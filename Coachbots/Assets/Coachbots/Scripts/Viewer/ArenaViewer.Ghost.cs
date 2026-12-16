using System.Collections.Generic;
using System.Diagnostics;
using Coachbots.Api;
using Coachbots.Sim;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>
    /// Before/after ghost overlay. When a robot is fielding a coached version, the previous version is
    /// played on the same seed, arena and opponent in the background, and its path is drawn faintly
    /// under the live match so you can see where the coaching changed things.
    /// Runs on the main thread a few milliseconds per frame (bot code isn't safe to run on two threads).
    /// Key: G toggles the ghosts.
    /// </summary>
    public sealed partial class ArenaViewer
    {
        private sealed class GhostRun
        {
            public int Side;
            public string Name;
            public Match Match;
            public readonly List<Vector2> Pos = new List<Vector2>();
            public readonly List<float> Heading = new List<float>();
            public int DeathTick = -1;
            public MatchResult Result;
            public float Integrity;
            /// <summary>First live tick where the new version's position differs noticeably from the old one's.</summary>
            public int SplitTick = -1;
            public Vector2 SplitAt;
            public bool Ready => Result != null;
        }

        private const float GhostSplitDistance = 20f;
        private const double GhostMsPerFrame = 6.0;

        private readonly GhostRun[] _ghosts = new GhostRun[2];
        private bool _showGhosts = true;
        private readonly Stopwatch _ghostClock = new Stopwatch();

        private ArenaConfig BuildMatchConfig()
        {
            var cfg = new ArenaConfig();
            _arenas[_arenaPicked].ApplyTo(cfg);
            cfg.RadarSeesThroughCover = _radarThroughCover;
            cfg.RadarMovingRangeMultiplier = _radarMoving;
            cfg.RadarStillRangeMultiplier = _radarStill;
            cfg.TeamMode = _mode == ModeTeams;
            cfg.DroneCount = _droneCount;
            return cfg;
        }

        /// <summary>Sets up a ghost for each side whose bot was coached from an earlier version.</summary>
        private void StartGhosts()
        {
            _ghosts[0] = null; _ghosts[1] = null;
            if (RobotCount != 2) return; // before/after ghosts are for one-on-one matches only
            for (int side = 0; side < 2; side++)
            {
                _ghosts[side] = null;
                BotRecord current = Library.Bots[_botPicked[side]];
                BotRecord parent = Library.ParentOf(current);
                if (parent == null) continue;
                BotRecord foe = Library.Bots[_botPicked[1 - side]];
                IBot old = parent.Make(), opp = foe.Make();
                Match m = side == 0
                    ? new Match(BuildMatchConfig(), seed, old, opp, parent.Name, foe.Name)
                    : new Match(BuildMatchConfig(), seed, opp, old, foe.Name, parent.Name);
                _ghosts[side] = new GhostRun { Side = side, Name = parent.Name, Match = m };
            }
        }

        /// <summary>Advances unfinished ghost matches within a small per-frame time budget.</summary>
        private void StepGhosts()
        {
            _ghostClock.Restart();
            foreach (GhostRun g in _ghosts)
            {
                if (g == null || g.Ready) continue;
                while (!g.Match.IsOver && _ghostClock.Elapsed.TotalMilliseconds < GhostMsPerFrame)
                {
                    Record(g);
                    g.Match.Step();
                }
                if (g.Match.IsOver)
                {
                    Record(g);
                    g.Result = g.Match.Result;
                    g.Integrity = g.Match.Robots[g.Side].Integrity;
                    g.Match = null; // free the bots
                }
                if (_ghostClock.Elapsed.TotalMilliseconds >= GhostMsPerFrame) break;
            }
        }

        private static void Record(GhostRun g)
        {
            Robot r = g.Match.Robots[g.Side];
            if (g.Pos.Count > g.Match.Tick) return;
            g.Pos.Add(V(r.Position));
            g.Heading.Add(r.Heading);
            if (!r.Alive && g.DeathTick < 0) g.DeathTick = g.Match.Tick;
        }

        /// <summary>Called after each live tick: notes where the live robot first leaves the ghost's path.</summary>
        private void TrackGhostSplit()
        {
            foreach (GhostRun g in _ghosts)
            {
                if (g == null || g.SplitTick >= 0) continue;
                int t = _match.Tick;
                if (t >= g.Pos.Count) continue;
                Vector2 live = V(_match.Robots[g.Side].Position);
                if (Vector2.Distance(live, g.Pos[t]) > GhostSplitDistance) { g.SplitTick = t; g.SplitAt = g.Pos[t]; }
            }
        }

        // ------------------------------------------------------------ drawing

        private void DrawGhosts()
        {
            if (!_showGhosts) return;
            foreach (GhostRun g in _ghosts)
            {
                if (g == null || g.Pos.Count == 0) continue;
                Color team = NeonPalette.Teams[g.Side];
                Color faint = NeonPalette.WithAlpha(Color.Lerp(team, Color.white, 0.35f), 0.32f);
                int t = Mathf.Min(_match.Tick, g.Pos.Count - 1);

                // Path so far, sampled every few ticks.
                Vector2 prev = g.Pos[0];
                for (int i = 6; i <= t; i += 6)
                {
                    Vector2 p = g.Pos[i];
                    _canvas.Dashed(prev, p, 5f, 5f, 1.2f, faint, 0f);
                    prev = p;
                }

                bool dead = g.DeathTick >= 0 && _match.Tick >= g.DeathTick;
                Vector2 at = g.Pos[t];
                if (dead)
                {
                    _canvas.Line(at + new Vector2(-14f, -14f), at + new Vector2(14f, 14f), 1.6f, faint, 0.3f);
                    _canvas.Line(at + new Vector2(-14f, 14f), at + new Vector2(14f, -14f), 1.6f, faint, 0.3f);
                    _labels.Add("ghost" + g.Side, $"{g.Name.ToUpperInvariant()} OUT {FormatTime(g.DeathTick * _cfg.Dt)}", at + new Vector2(0f, -30f), 8f, faint, TextAlign.Center, 0.1f, 1, at);
                }
                else if (_match.Tick < g.Pos.Count || g.Ready)
                {
                    float L = _cfg.RobotLength, W = _cfg.RobotWidth;
                    _canvas.PushTransform(at, g.Heading[t]);
                    _canvas.DashedRect(new Vector2(-L * 0.5f, -W * 0.5f), new Vector2(L * 0.5f, W * 0.5f), 6f, 5f, 1.3f, faint, 0.2f);
                    _canvas.Line(new Vector2(L * 0.15f, 0f), new Vector2(L * 0.55f, 0f), 1.3f, faint, 0.2f);
                    _canvas.PopTransform();
                    _labels.Add("ghost" + g.Side, g.Name.ToUpperInvariant(), at + new Vector2(0f, -44f), 8f, faint, TextAlign.Center, 0.1f, 1, at);
                }

                if (g.SplitTick >= 0)
                {
                    _canvas.Circle(g.SplitAt, 6f, 1.2f, faint, 0.3f, 12);
                    _labels.Add("split" + g.Side, $"PATHS SPLIT {FormatTime(g.SplitTick * _cfg.Dt)}", g.SplitAt + new Vector2(0f, 14f), 7.5f, faint, TextAlign.Center, 0.1f, 1, g.SplitAt);
                }
            }
        }

        /// <summary>One line per ghost for the HUD, e.g. "GHOST BRAWLER V1: LOST · KNOCKOUT · 18.3S".</summary>
        private string GhostSummary(GhostRun g)
        {
            if (!g.Ready) return $"GHOST {g.Name.ToUpperInvariant()}: RUNNING {g.Pos.Count * 100 / Mathf.Max(1, _cfg.MaxTicks)}%";
            string outcome = g.Result.Winner < 0 ? "DRAW" : g.Result.Winner == g.Side ? "WON" : "LOST";
            return $"GHOST {g.Name.ToUpperInvariant()}: {outcome}  ·  {g.Result.Reason.ToUpperInvariant()}  ·  {FormatTime(g.Result.Seconds)}  ·  INTEGRITY {g.Integrity * 100f:0}%";
        }

        private void DrawGhostHud(float w)
        {
            if (_ghosts[0] == null && _ghosts[1] == null) return;
            float y = 36f;
            for (int side = 0; side < 2; side++)
            {
                GhostRun g = _ghosts[side];
                if (g == null) continue;
                Color c = NeonPalette.WithAlpha(NeonPalette.Teams[side], _showGhosts ? 0.7f : 0.35f);
                _canvas.Text(GhostSummary(g) + (_showGhosts ? "" : "  (HIDDEN)"), new Vector2(w * 0.5f, y), 8.5f, c, TextAlign.Center, 0.2f);
                y += 15f;
            }
        }
    }
}
