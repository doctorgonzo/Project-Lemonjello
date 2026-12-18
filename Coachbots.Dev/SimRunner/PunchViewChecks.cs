using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Punch;
using Coachbots.PunchWire;

namespace Coachbots.Dev
{
    /// <summary>
    /// Punch!'s wireframe view (phase 2), engine-free: the pose library, the skeleton, the camera, hidden-line order, and
    /// whole fights rendered frame by frame (the opponent stays on screen and readable; watching never changes a fight).
    /// </summary>
    internal static class PunchViewChecks
    {
        public static void Run(Action<string, bool> check)
        {
            Console.WriteLine();
            Console.WriteLine("=== Punch!: wireframe view ===");
            Poses(check);
            CameraMaths(check);
            Fights(check);
            Contact(check);
        }

        /// <summary>
        /// Punches that land look like they land (designer 2026-12-18: "the punches still don't really look like they're
        /// connecting"): on the frame a punch lands, the puncher's glove is at the spot it hit, at 60 frames a second.
        /// </summary>
        private static void Contact(Action<string, bool> check)
        {
            int landed = 0, close = 0, blocked = 0, blockedClose = 0, boneBad = 0, frames = 0;
            double sum = 0, worst = 0;
            foreach (int seed in new[] { 5, 23, 61 })
            {
                var m = new PunchMatch(new PunchConfig(), seed, new PunchOrders { Aggression = Aggression.Pressure }, new PunchOrders { Target = Target.Body });
                var rigs = new[] { new WireRig(0), new WireRig(1) };
                rigs[0].Other = rigs[1]; rigs[1].Other = rigs[0];
                int seen = 0;
                while (!m.IsOver)
                {
                    if (m.Phase == PunchPhase.BetweenRounds) { m.StartNextRound(); continue; }
                    m.Step();
                    foreach (WireRig r in rigs) r.Update(m, m.Config.Dt);
                    foreach (WireRig r in rigs) r.Connect();
                    frames++;
                    foreach (WireRig r in rigs)
                        if (MathF.Abs(V3.Distance(r.World[(int)Joint.ShoulderL], r.World[(int)Joint.ElbowL]) - WireSkeleton.UpperArm) > 0.3f
                            || MathF.Abs(V3.Distance(r.World[(int)Joint.ElbowR], r.World[(int)Joint.GloveR]) - WireSkeleton.Forearm) > 0.3f) boneBad++;
                    for (; seen < m.Events.Count; seen++)
                    {
                        PunchEvent e = m.Events[seen];
                        if (e.Type == PunchEventType.Landed)
                        {
                            var def = m.Config.Punch(e.Punch);
                            WireRig a = rigs[e.Fighter], d = rigs[1 - e.Fighter];
                            V3 glove = a.World[(int)(def.Hand == Side.Left ? Joint.GloveL : Joint.GloveR)];
                            V3 spot = d.World[(int)(def.Zone == Zone.Head ? Joint.Head : Joint.Chest)];
                            float gap = V3.Distance(glove, spot);
                            landed++; sum += gap; worst = Math.Max(worst, gap);
                            if (Environment.GetEnvironmentVariable("PUNCH_CONTACT_DEBUG") == "1") Console.WriteLine($"    {e.Punch,-13} by {e.Fighter} gap {gap,5:0.0} dy {glove.Y - spot.Y,6:0.0} apart {V3.Distance(a.Position, d.Position),5:0.0} victim {m.Fighters[1 - e.Fighter].State} def {m.Fighters[1 - e.Fighter].Defense} attacker {m.Fighters[e.Fighter].State}");
                            if (gap < 22f) close++;
                        }
                        else if (e.Type == PunchEventType.Blocked)
                        {
                            var def = m.Config.Punch(e.Punch);
                            WireRig a = rigs[1 - e.Fighter], d = rigs[e.Fighter];
                            V3 glove = a.World[(int)(def.Hand == Side.Left ? Joint.GloveL : Joint.GloveR)];
                            float gap = MathF.Min(V3.Distance(glove, d.World[(int)Joint.GloveL]), V3.Distance(glove, d.World[(int)Joint.GloveR]));
                            blocked++; if (gap < 22f) blockedClose++;
                        }
                    }
                }
            }
            Console.WriteLine($"  contact: {landed} landed, glove to the spot it hit: mean {sum / Math.Max(1, landed):0.0} cm, worst {worst:0.0} cm, within a glove's width {100.0 * close / Math.Max(1, landed):0}%; "
                              + $"{blocked} blocked, glove on a glove {100.0 * blockedClose / Math.Max(1, blocked):0}%");
            check($"punch view: a punch that lands has its glove on the spot ({100.0 * close / Math.Max(1, landed):0}% within a glove's width, mean {sum / Math.Max(1, landed):0.0} cm)", landed > 100 && close >= landed * 0.95);
            check($"punch view: a blocked punch arrives on the gloves ({100.0 * blockedClose / Math.Max(1, blocked):0}%)", blocked > 30 && blockedClose >= blocked * 0.9);
            check($"punch view: reaching for the target never stretches an arm ({boneBad} of {frames} frames)", boneBad == 0);
        }

        private static void Poses(Action<string, bool> check)
        {
            const float arm = WireSkeleton.UpperArm + WireSkeleton.Forearm;
            var over = new List<string>();
            var stretched = new List<string>();
            var j = new V3[(int)Joint.Count];
            foreach (var (name, p) in WirePoses.All)
            {
                if (WireSkeleton.Reach(p, true) > arm) over.Add($"{name} L {WireSkeleton.Reach(p, true):0}");
                if (WireSkeleton.Reach(p, false) > arm) over.Add($"{name} R {WireSkeleton.Reach(p, false):0}");
                WireSkeleton.Solve(p, j);
                bool Bone(Joint a, Joint b, float len) => MathF.Abs(V3.Distance(j[(int)a], j[(int)b]) - len) < 0.2f;
                if (!(Bone(Joint.ShoulderL, Joint.ElbowL, WireSkeleton.UpperArm) && Bone(Joint.ElbowL, Joint.GloveL, WireSkeleton.Forearm)
                      && Bone(Joint.ShoulderR, Joint.ElbowR, WireSkeleton.UpperArm) && Bone(Joint.ElbowR, Joint.GloveR, WireSkeleton.Forearm)
                      && Bone(Joint.HipL, Joint.KneeL, WireSkeleton.Thigh) && Bone(Joint.KneeL, Joint.FootL, WireSkeleton.Shin)
                      && Bone(Joint.HipR, Joint.KneeR, WireSkeleton.Thigh) && Bone(Joint.KneeR, Joint.FootR, WireSkeleton.Shin))
                    || j.Any(v => !v.IsFinite))
                    stretched.Add(name);
            }
            check($"punch view: every pose's gloves are within arm's reach ({(over.Count == 0 ? "all" : string.Join(", ", over))})", over.Count == 0);
            check($"punch view: arms and legs keep their length in every pose ({WirePoses.All.Length} poses{(stretched.Count > 0 ? "; off: " + string.Join(", ", stretched) : "")})", stretched.Count == 0);

            V3 G(WirePose p, Joint which) { var jj = new V3[(int)Joint.Count]; WireSkeleton.Solve(p, jj); return jj[(int)which]; }
            V3 guardL = G(WirePoses.GuardNormal, Joint.GloveL), guardR = G(WirePoses.GuardNormal, Joint.GloveR);
            bool jab = G(WirePoses.JabOut, Joint.GloveL).Z > guardL.Z + 25f;
            bool cross = G(WirePoses.CrossOut, Joint.GloveR).Z > guardR.Z + 25f;
            bool leadHook = G(WirePoses.LeadHookOut, Joint.GloveL).X > G(WirePoses.LeadHookTell, Joint.GloveL).X + 25f;
            bool rearHook = G(WirePoses.RearHookOut, Joint.GloveR).X < G(WirePoses.RearHookTell, Joint.GloveR).X - 25f;
            bool upper = G(WirePoses.UppercutOut, Joint.GloveR).Y > G(WirePoses.UppercutTell, Joint.GloveR).Y + 30f;
            float chestY = G(WirePoses.GuardNormal, Joint.Chest).Y;
            bool body = G(WirePoses.LeadBodyOut, Joint.GloveL).Y < chestY && G(WirePoses.RearBodyOut, Joint.GloveR).Y < chestY;
            bool down = G(WirePoses.Down, Joint.Head).Y < 60f && G(WirePoses.Down, Joint.Head).Y < G(WirePoses.GuardNormal, Joint.Head).Y * 0.35f;
            check($"punch view: punches read right (straights reach out, hooks swing across, the uppercut rises, body shots go low, down is down)",
                  jab && cross && leadHook && rearHook && upper && body && down);
        }

        private static void CameraMaths(Action<string, bool> check)
        {
            var cam = new WireCamera { Position = new V3(0f, 100f, 0f), Target = new V3(0f, 100f, 500f) };
            cam.Update();
            cam.Project(new V3(0f, 100f, 300f), out P2 centre, out float depth);
            cam.Project(new V3(50f, 100f, 300f), out P2 right, out _);
            cam.Project(new V3(0f, 150f, 300f), out P2 up, out _);
            bool behind = !cam.Project(new V3(0f, 100f, -50f), out _, out _);
            bool clipped = cam.ProjectSegment(new V3(0f, 100f, -200f), new V3(0f, 100f, 200f), out _, out _, out _);
            check("punch view: the camera projects ahead to the centre, right to the right, up to up, and clips what's behind it",
                  MathF.Abs(centre.X) < 0.01f && MathF.Abs(centre.Y) < 0.01f && MathF.Abs(depth - 300f) < 0.01f && right.X > 1f && up.Y > 1f && behind && clipped);
        }

        private static void Fights(Action<string, bool> check)
        {
            int frames = 0, headOnScreen = 0, clear = 0, sorted = 0, finite = 0, maxItems = 0, cameraOut = 0, apart = 0, clinchBlocked = 0, clinchFrames = 0;
            float minHeight = float.MaxValue;
            bool same = true, tellRose = true;
            var list = new DrawList();
            foreach (int seed in new[] { 3, 17, 42, 99 })
            {
                var orders = seed == 99
                    // Backed onto the ropes all fight: the camera has nowhere to go behind.
                    ? new[] { new PunchOrders { Aggression = Aggression.Survive, Guard = Guard.High }, new PunchOrders { Aggression = Aggression.Pressure, Range = RangePref.Inside } }
                    : new[] { new PunchOrders { Aggression = Aggression.Pressure }, new PunchOrders { Target = Target.Body, Guard = Guard.High } };
                var watched = new PunchMatch(new PunchConfig(), seed, orders[0], orders[1]);
                var plain = new PunchMatch(new PunchConfig(), seed, orders[0], orders[1]);
                var rigs = new[] { new WireRig(0), new WireRig(1) };
                var scene = new WireScene { Player = 0 };
                float lastTell = 0f;
                while (!watched.IsOver)
                {
                    if (watched.Phase == PunchPhase.BetweenRounds) { watched.StartNextRound(); continue; }
                    watched.Step();
                    if (watched.Tick % 3 != 0) continue;
                    foreach (WireRig r in rigs) r.Update(watched, 3f / 60f);
                    // A punch's tell only rises through its wind-up.
                    PunchFighter opp = watched.Fighters[1];
                    if (opp.State == FighterState.WindUp && rigs[1].Tell + 1e-4f < lastTell && opp.StateTicks < opp.StateTotal - 3) tellRose = false;
                    lastTell = opp.State == FighterState.WindUp ? rigs[1].Tell : 0f;

                    scene.Build(watched, rigs, 3f / 60f, list);
                    frames++;
                    maxItems = Math.Max(maxItems, list.Items.Count);
                    if (list.Points.All(p => float.IsFinite(p.X) && float.IsFinite(p.Y))) finite++;
                    V3 cp = scene.Camera.Position;
                    float ring = watched.Config.RingSize;
                    if (cp.X < -71f || cp.X > ring + 71f || cp.Z < -71f || cp.Z > ring + 71f) cameraOut++;
                    if (scene.OpponentHeadVisible && MathF.Abs(scene.OpponentHead.X) < 900f && MathF.Abs(scene.OpponentHead.Y) < 520f) headOnScreen++;
                    if (!watched.Fighters[1].Down) minHeight = MathF.Min(minHeight, scene.OpponentHeight);
                    float dx = scene.OpponentHead.X - scene.PlayerHead.X, dy = scene.OpponentHead.Y - scene.PlayerHead.Y;
                    // In a clinch (or with one down) the heads really are together; judge the ghost when they're apart.
                    bool together = watched.Fighters[0].State == FighterState.Clinch || watched.Fighters[1].State == FighterState.Clinch
                                    || watched.Fighters[0].Down || watched.Fighters[1].Down
                                    // Throwing a punch, his head goes at the other man's on purpose (he steps in to reach).
                                    || watched.Fighters[0].State == FighterState.WindUp || watched.Fighters[0].State == FighterState.Recover;
                    bool isClear = MathF.Sqrt(dx * dx + dy * dy) > 110f;
                    if (together) { clinchFrames++; if (!isClear) clinchBlocked++; }
                    else { apart++; if (isClear) clear++; }
                    // The opponent's faces (the filled ones) come back to front.
                    float last = float.MaxValue; bool ok = true;
                    foreach (DrawItem it in list.Items) if (it.Kind == DrawKind.Polygon && it.Fill.A > 0f && !it.NoGlow) { if (it.Depth > last + 1e-3f) { ok = false; break; } last = it.Depth; }
                    if (ok) sorted++;
                }
                plain.RunToEnd();
                same &= plain.StateHash() == watched.StateHash() && plain.Events.Count == watched.Events.Count;
            }
            check($"punch view: watching a fight never changes it", same);
            check($"punch view: every frame's points are finite ({finite}/{frames})", finite == frames);
            check($"punch view: the opponent's faces are drawn back to front ({sorted}/{frames} frames)", sorted == frames);
            check($"punch view: the opponent's head stays on screen from behind the fighter ({headOnScreen * 100f / frames:0.0}% of frames)", headOnScreen >= frames * 0.98f);
            check($"punch view: the opponent stays big ({minHeight:0} px tall at the smallest, standing)", minHeight >= 300f);
            check($"punch view: the player's ghost doesn't sit on the opponent's head ({clear * 100f / apart:0.0}% of frames clear while apart and not punching; {clinchBlocked}/{clinchFrames} clinch, knockdown or punching frames overlap)", clear >= apart * 0.95f);
            check($"punch view: the camera never leaves the ring for the seats ({cameraOut} frames out)", cameraOut == 0);
            check($"punch view: a punch's tell only builds through its wind-up", tellRose);
            check($"punch view: frames stay cheap ({maxItems} draw items at most)", maxItems < 4000);
        }
    }
}
