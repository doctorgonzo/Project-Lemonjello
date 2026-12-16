using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Coachbots.Net;
using Coachbots.Sim;

namespace Coachbots.Dev
{
    /// <summary>
    /// Multiplayer checks. This half: the client's mirror match and playback clock (phase 2). NetChecks.Server.cs: the real
    /// server over WebSockets, rooms, seats and sign-in (phases 1 and 3).
    /// </summary>
    public static partial class NetChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine("== multiplayer client mirror (phase 2)");
            MirrorChecks(check);
            ClockChecks(check);
            ServerChecks(check);
        }

        // ------------------------------------------------------------------ phase 2: the client's mirror

        /// <summary>Frames as the server sends them: tick 0, then every 3rd tick and the last, each with its new events.</summary>
        private static List<Frame> LocalFrames(MatchSettings s, out Match local)
        {
            local = MatchSetup.Build(s);
            var frames = new List<Frame> { Frame.Capture(local, 0) };
            int sent = local.Events.Count;
            while (!local.IsOver)
            {
                local.Step();
                if (local.Tick % Room3 == 0 || local.IsOver) { frames.Add(Frame.Capture(local, sent)); sent = local.Events.Count; }
            }
            return frames;
        }

        private static MatchStartInfo StartOf(Match m, MatchSettings s) => new MatchStartInfo
        {
            RoomId = "TEST", Settings = s,
            Names = m.Robots.Select(r => r.Name).ToArray(), Chassis = m.Robots.Select(r => r.Chassis).ToArray(), Teams = m.Robots.Select(r => r.Team).ToArray(),
        };

        private static MatchEndInfo EndOf(Match m) => new MatchEndInfo { Winner = m.Result.Winner, Reason = m.Result.Reason ?? "", Ticks = m.Result.Ticks, StateHash = m.StateHash() };

        private static bool Close(float a, float b, float tol) => MathF.Abs(a - b) <= tol;
        private static bool CloseAngle(float a, float b) => MathF.Abs(Api.ArenaMath.NormalizeAngle(a - b)) <= 0.01f;

        /// <summary>The mirror's match, captured, against a server frame: exact except for float rounding in angles.</summary>
        private static bool MirrorEquals(Frame want, Match mirror)
        {
            Frame got = Frame.Capture(mirror, mirror.Events.Count);
            if (got.Tick != want.Tick || got.Robots.Length != want.Robots.Length) return false;
            for (int i = 0; i < want.Robots.Length; i++)
            {
                RobotState a = want.Robots[i], b = got.Robots[i];
                if (!a.Position.Equals(b.Position) || a.Heading != b.Heading || a.Speed != b.Speed || !CloseAngle(a.Turret, b.Turret) || !CloseAngle(a.Radar, b.Radar)
                    || a.Energy != b.Energy || !Close(a.RadarRange, b.RadarRange, 0.01f) || a.Integrity != b.Integrity || a.Alive != b.Alive || a.CanMove != b.CanMove
                    || a.SittingDuck != b.SittingDuck || a.Repairing != b.Repairing || a.StillUpClose != b.StillUpClose) return false;
                for (int p = 0; p < a.PartHealth.Length; p++) if (a.PartHealth[p] != b.PartHealth[p] || a.PartArmor[p] != b.PartArmor[p]) return false;
            }
            Frame wa = new Frame { Projectiles = want.Projectiles, Pickups = want.Pickups, Drones = want.Drones, Cover = want.Cover, CoverFull = want.CoverFull };
            Frame ga = new Frame { Projectiles = got.Projectiles, Pickups = got.Pickups, Drones = got.Drones, Cover = got.Cover, CoverFull = got.CoverFull };
            return Codec.FrameMessage(wa).AsSpan().SequenceEqual(Codec.FrameMessage(ga));
        }

        private static void MirrorChecks(Action<string, bool> check)
        {
            var settings = new[]
            {
                new MatchSettings { Arena = 2, Seed = 1234, Bots = new[] { "Skirmisher", "Dart", "Titan", "Sniper" }, Drones = 3 },
                new MatchSettings { Arena = 0, Seed = 42, Bots = new[] { "Brawler", "Sniper" } },
                new MatchSettings { Arena = 4, Seed = 7, Bots = new[] { "Dart", "Titan", "Skirmisher", "Brawler" }, Teams = true, Drones = 6 },
            };
            bool exact = true, eventsOk = true, endOk = true, built = true;
            float worstGap = 0f, worstMid = 0f;
            int frames = 0;
            foreach (MatchSettings s in settings)
            {
                List<Frame> fs = LocalFrames(s, out Match local);
                var mirror = new MatchMirror(StartOf(local, s));
                built &= mirror.Match.Robots.Select(r => r.Chassis).SequenceEqual(local.Robots.Select(r => r.Chassis)) && mirror.Match.Teams == local.Teams;
                // Replay the local match alongside, to measure how far interpolated ticks are from the truth.
                Match truth = MatchSetup.Build(s);
                foreach (Frame f in fs) mirror.Push(f);
                mirror.PushEnd(EndOf(local));
                int fi = 0;
                exact &= MirrorEquals(fs[0], mirror.Match);
                while (mirror.Advance())
                {
                    truth.Step();
                    int t = mirror.Match.Tick;
                    while (fi + 1 < fs.Count && fs[fi + 1].Tick <= t) fi++;
                    if (fs[fi].Tick == t) { exact &= MirrorEquals(fs[fi], mirror.Match); frames++; }
                    else
                        for (int i = 0; i < truth.Robots.Count; i++)
                            worstGap = MathF.Max(worstGap, Api.Vec2.Distance(truth.Robots[i].Position, mirror.Match.Robots[i].Position));
                }
                eventsOk &= mirror.Match.Events.Select(x => x.ToString()).SequenceEqual(local.Events.Select(x => x.ToString()));
                endOk &= mirror.Match.IsOver && mirror.Match.Result.Winner == local.Result.Winner && mirror.Match.Result.Reason == local.Result.Reason
                    && mirror.Match.Tick == local.Tick;

                // A late watcher: frames from the 60th on.
                var late = new MatchMirror(StartOf(local, s));
                foreach (Frame f in fs.Skip(60)) late.Push(f);
                late.PushEnd(EndOf(local));
                while (late.Advance()) { }
                int lateEvents = fs.Skip(60).Sum(f => f.Events.Length);
                endOk &= late.Match.IsOver && late.Match.Events.Count == lateEvents && MirrorEquals(fs[fs.Count - 1], late.Match);
                worstMid = MathF.Max(worstMid, 0f);
            }
            check($"the client's mirror match builds the same robots, chassis and teams as the server", built);
            check($"the mirror equals the server's state on every frame ({frames} frames over 3 matches; 1v1, 4-robot, 2v2 with 6 drones)", exact);
            check($"between frames, interpolated robots stay close to the true positions (worst {worstGap:0.00} units)", worstGap < 3f);
            check("the mirror plays every event once, in order, on its own tick", eventsOk);
            check("the mirror ends on the right tick with the server's result, also for a late watcher", endOk);
        }

        private static void ClockChecks(Action<string, bool> check)
        {
            // Frames arrive every 50 ms with up to 30 ms of jitter; the game renders at 60 fps. Then a 400 ms stall.
            var clock = new PlaybackClock();
            var rng = new Random(5);
            const float dt = 1f / 60f;
            int received = 0, shown = 0, minBuf = int.MaxValue, maxBuf = 0, stallMax = 0;
            float nextArrival = 0f;
            int shownAt10 = 0;
            for (int frame = 0; frame < 60 * 20; frame++)
            {
                float now = frame * dt;
                bool stall = now > 12f && now < 12.4f;
                while (!stall && nextArrival <= now) { received += 3; nextArrival += 0.05f + (float)(rng.NextDouble() * 0.03 - 0.015); }
                int buffered = received - shown;
                shown += clock.TicksToAdvance(dt, dt, buffered, false);
                buffered = received - shown;
                if (now > 2f && now < 12f) { minBuf = Math.Min(minBuf, buffered); maxBuf = Math.Max(maxBuf, buffered); }
                if (now > 12f && now < 14f) stallMax = Math.Max(stallMax, buffered);
                if (frame == 60 * 10) shownAt10 = shown;
            }
            int finalBuf = received - shown;
            check($"playback runs at match speed about 100 ms behind the newest frame (buffer {minBuf}-{maxBuf} ticks with jitter; {shownAt10} ticks shown in 10 s)",
                minBuf >= 0 && maxBuf <= 14 && shownAt10 > 570 && shownAt10 < 610);
            check($"after a 400 ms network stall, playback catches up (buffer peaked at {stallMax} ticks, back to {finalBuf})", finalBuf <= 12);
        }
    }
}
