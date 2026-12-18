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
            Moves(check);
        }

        /// <summary>
        /// Punches that land look like they land (designer 2026-12-18: "the punches still don't really look like they're
        /// connecting"): on the frame a punch lands, the puncher's glove is at the spot it hit, at 60 frames a second.
        /// </summary>
        private static void Contact(Action<string, bool> check)
        {
            int landed = 0, close = 0, blocked = 0, blockedClose = 0, boneBad = 0, frames = 0;
            double sum = 0, worst = 0;
            PunchStyle lefty = PunchOpponents.ById("duarte");
            foreach (int seed in new[] { 5, 23, 61, 77 })
            {
                // The last one against a southpaw: his punches come from the other glove.
                var m = new PunchMatch(new PunchConfig(), seed, new PunchOrders { Aggression = Aggression.Pressure }, new PunchOrders { Target = Target.Body }, false, "A", "B", null, seed == 77 ? lefty : null);
                Joint GloveOf(int who, Side hand) => (hand == Side.Left) != m.Fighters[who].Style.Southpaw ? Joint.GloveL : Joint.GloveR;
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
                            V3 glove = a.World[(int)GloveOf(e.Fighter, def.Hand)];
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
                            V3 glove = a.World[(int)GloveOf(1 - e.Fighter, def.Hand)];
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

        /// <summary>2026-12-18: feet that step, getting up by way of a knee, a fold for body shots, and how each one stands when it's over.</summary>
        private static void Moves(Action<string, bool> check)
        {
            int planted = 0, slid = 0, stretched = 0, sunk = 0, frames = 0, ups = 0, kneels = 0, folds = 0, ended = 0, endRight = 0, steps = 0;
            for (int seed = 1; seed <= 24; seed++)
            {
                var m = new PunchMatch(new PunchConfig(), seed, new PunchOrders { Aggression = Aggression.Pressure, Target = Target.Body }, new PunchOrders { Aggression = Aggression.AllOut }, false, "A", "B",
                    null, seed % 2 == 0 ? PunchOpponents.ById("duarte") : null);
                var rigs = new[] { new WireRig(0), new WireRig(1) };
                rigs[0].Other = rigs[1]; rigs[1].Other = rigs[0];
                var feet = new V3[4]; var was = new bool[4]; var wasDown = new bool[2]; var rising = new int[2];
                int over = 0;
                while (over < 90)
                {
                    if (m.IsOver) over++;
                    else if (m.Phase == PunchPhase.BetweenRounds) { m.StartNextRound(); continue; }
                    else m.Step();
                    foreach (WireRig r in rigs) r.Update(m, m.Config.Dt);
                    foreach (WireRig r in rigs) r.Connect();
                    frames++;
                    for (int i = 0; i < 2; i++)
                    {
                        WireRig r = rigs[i];
                        for (int k = 0; k < 2; k++)
                        {
                            int id = i * 2 + k;
                            bool on = r.Planted(k);
                            if (on && was[id]) { planted++; if (V3.Distance(feet[id], r.Foot(k)) > 0.01f) slid++; }
                            if (was[id] && !on) steps++;
                            was[id] = on; feet[id] = r.Foot(k);
                            Joint hip = k == 0 ? Joint.HipL : Joint.HipR;
                            if (MathF.Abs(V3.Distance(r.World[(int)hip], r.World[(int)hip + 1]) - WireSkeleton.Thigh) > 0.4f || MathF.Abs(V3.Distance(r.World[(int)hip + 1], r.World[(int)hip + 2]) - WireSkeleton.Shin) > 0.4f) stretched++;
                        }
                        for (int j = 0; j < r.World.Length; j++) if (r.World[j].Y < -3f || !r.World[j].IsFinite) { sunk++; break; }
                        PunchFighter f = m.Fighters[i];
                        if (wasDown[i] && !f.Down && !m.IsOver) { ups++; rising[i] = 30; }
                        if (rising[i] > 0 && --rising[i] == 0 && r.Pose.Kneel > 0.5f) kneels++;
                        if (f.Down && !wasDown[i] && m.Events[m.Events.Count - 1].Type == PunchEventType.Knockdown && m.Events[m.Events.Count - 1].Value > 0.5f) folds++;
                        wasDown[i] = f.Down;
                    }
                }
                int w = m.Result.Winner;
                if (w < 0) continue;
                ended++;
                V3[] a = rigs[w].World;
                if (a[(int)Joint.GloveL].Y > a[(int)Joint.Head].Y && a[(int)Joint.GloveR].Y > a[(int)Joint.Head].Y && rigs[1 - w].World[(int)Joint.Head].Y < a[(int)Joint.Head].Y) endRight++;
            }
            Console.WriteLine($"  moves: {steps} steps, {planted} planted foot-frames ({slid} slid), {ups} get-ups ({kneels} through a knee), {folds} body knockdowns, {sunk} of {frames} frames under the canvas");
            check($"punch view: planted feet stay put ({slid} slid of {planted}) and the fighters step ({steps})", slid == 0 && steps > 500);
            check($"punch view: legs never stretch or go through the canvas ({stretched} stretched, {sunk} sunk)", stretched == 0 && sunk == 0);
            check($"punch view: getting up goes by way of a knee ({kneels} of {ups})", ups > 5 && kneels >= ups * 0.9f);
            check($"punch view: at the end the winner's gloves are up and the loser's head is below his ({endRight} of {ended})", ended > 10 && endRight == ended);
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
            V3 fold = G(WirePoses.Crumple, Joint.KneeL), foldR = G(WirePoses.Crumple, Joint.KneeR), foldHand = G(WirePoses.Crumple, Joint.GloveL), kneel = G(WirePoses.Kneel, Joint.KneeR);
            check($"punch view: folded over he's on both knees and his gloves ({fold.Y:0}, {foldR.Y:0}, {foldHand.Y:0} cm up), and getting up he's on one ({kneel.Y:0})",
                MathF.Abs(fold.Y) < 9f && MathF.Abs(foldR.Y) < 9f && foldHand.Y > 0f && foldHand.Y < 22f && MathF.Abs(kneel.Y) < 9f);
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
