using System;
using Coachbots.Punch;

namespace Coachbots.PunchWire
{
    /// <summary>
    /// A body position, in the fighter's own frame (X to its right, Y up, Z toward the opponent, origin between its
    /// feet; orthodox, left foot forward). Gloves are placed relative to their shoulders so a punch follows the body's
    /// turn, and the elbows are found by IK, so arm lengths never change between poses. Poses blend field by field.
    /// </summary>
    public struct WirePose
    {
        /// <summary>How far the hips drop (bent knees).</summary>
        public float Crouch;
        /// <summary>Chest offset from over the hips: to the fighter's right, and forward.</summary>
        public float LeanSide, LeanFwd;
        /// <summary>Shoulder turn in degrees around the spine; positive turns the right shoulder back.</summary>
        public float Twist;
        /// <summary>Whole-body tilt around the feet, degrees; negative falls backward (knockdowns).</summary>
        public float Pitch;
        /// <summary>Head offset from its rest spot (a snap back when hit, a tuck behind the gloves).</summary>
        public V3 Head;
        /// <summary>Gloves relative to their own shoulder.</summary>
        public V3 GloveL, GloveR;
        /// <summary>Which way each elbow bends (a direction in the fighter's frame).</summary>
        public V3 PoleL, PoleR;
        /// <summary>0-1: sitting on the corner stool (the feet come forward under the knees).</summary>
        public float Sit;
        /// <summary>0-1: down on the rear knee (getting up off the canvas); 2: on both (folded over a body shot).</summary>
        public float Kneel;

        public static WirePose Lerp(WirePose a, WirePose b, float t) => new WirePose
        {
            Crouch = a.Crouch + (b.Crouch - a.Crouch) * t,
            LeanSide = a.LeanSide + (b.LeanSide - a.LeanSide) * t,
            LeanFwd = a.LeanFwd + (b.LeanFwd - a.LeanFwd) * t,
            Twist = a.Twist + (b.Twist - a.Twist) * t,
            Pitch = a.Pitch + (b.Pitch - a.Pitch) * t,
            Head = V3.Lerp(a.Head, b.Head, t),
            GloveL = V3.Lerp(a.GloveL, b.GloveL, t), GloveR = V3.Lerp(a.GloveR, b.GloveR, t),
            PoleL = V3.Lerp(a.PoleL, b.PoleL, t), PoleR = V3.Lerp(a.PoleR, b.PoleR, t),
            Sit = a.Sit + (b.Sit - a.Sit) * t,
            Kneel = a.Kneel + (b.Kneel - a.Kneel) * t,
        };
    }

    /// <summary>The pose library: the guards, each punch's tell (wind-up) and extension, the defences, and the rest.</summary>
    public static class WirePoses
    {
        private static readonly V3 ElbowL = new V3(-1f, -1.2f, -0.3f), ElbowR = new V3(1f, -1.2f, -0.4f);
        private static readonly V3 HookL = new V3(-1f, 0.25f, -0.1f), HookR = new V3(1f, 0.25f, -0.1f);

        private static WirePose P(float crouch, float side, float fwd, float twist, V3 gl, V3 gr, V3? pl = null, V3? pr = null, V3? head = null, float pitch = 0f) =>
            new WirePose { Crouch = crouch, LeanSide = side, LeanFwd = fwd, Twist = twist, GloveL = gl, GloveR = gr, PoleL = pl ?? ElbowL, PoleR = pr ?? ElbowR, Head = head ?? V3.Zero, Pitch = pitch };

        private static V3 V(float x, float y, float z) => new V3(x, y, z);

        // Guards: gloves relative to the shoulders.
        public static readonly WirePose GuardNormal = P(6f, 0f, 2f, 0f, V(12f, 10f, 27f), V(-13f, 6f, 24f));
        public static readonly WirePose GuardHigh = P(7f, 0f, 3f, 0f, V(13f, 20f, 22f), V(-14f, 18f, 20f), head: V(0f, -2f, -2f));
        public static readonly WirePose GuardLow = P(5f, 0f, 1f, 0f, V(7f, -16f, 28f), V(-9f, -20f, 24f));

        public static WirePose Guard(Guard g) => g == Coachbots.Punch.Guard.High ? GuardHigh : g == Coachbots.Punch.Guard.Low ? GuardLow : GuardNormal;

        // Punches: the tell (end of the wind-up), then the extension (when it lands).
        public static readonly WirePose JabTell = P(8f, 0f, 3f, -4f, V(10f, 6f, 20f), V(-13f, 8f, 24f));
        public static readonly WirePose JabOut = P(7f, 0f, 8f, 10f, V(16f, 5f, 58f), V(-13f, 10f, 22f));
        public static readonly WirePose CrossTell = P(9f, 0f, 0f, 14f, V(12f, 12f, 26f), V(-6f, 0f, 12f));
        public static readonly WirePose CrossOut = P(8f, 0f, 10f, -30f, V(10f, 14f, 22f), V(-18f, 6f, 58f));
        public static readonly WirePose LeadHookTell = P(9f, -4f, 3f, -14f, V(-8f, 4f, 22f), V(-14f, 14f, 22f), HookL);
        public static readonly WirePose LeadHookOut = P(8f, 4f, 6f, 30f, V(34f, 2f, 38f), V(-14f, 16f, 20f), HookL);
        public static readonly WirePose RearHookTell = P(9f, 4f, 2f, 18f, V(13f, 14f, 24f), V(10f, 2f, 18f), null, HookR);
        public static readonly WirePose RearHookOut = P(8f, -4f, 6f, -32f, V(13f, 16f, 22f), V(-36f, 2f, 36f), null, HookR);
        public static readonly WirePose UppercutTell = P(20f, 2f, 6f, 10f, V(12f, 12f, 24f), V(-4f, -30f, 14f), null, V(1f, -1f, 0f));
        public static readonly WirePose UppercutOut = P(4f, 0f, 8f, -24f, V(12f, 14f, 22f), V(-14f, 24f, 40f), null, V(0.5f, -1f, 0.3f));
        public static readonly WirePose LeadBodyTell = P(18f, -8f, 8f, -8f, V(-6f, -28f, 18f), V(-13f, 8f, 22f), V(-1f, -0.6f, 0f));
        public static readonly WirePose LeadBodyOut = P(20f, -10f, 10f, 26f, V(22f, -44f, 34f), V(-13f, 10f, 20f), V(-1f, -0.4f, 0f));
        public static readonly WirePose RearBodyTell = P(18f, 8f, 8f, 12f, V(12f, 10f, 24f), V(8f, -30f, 12f), null, V(1f, -0.6f, 0f));
        public static readonly WirePose RearBodyOut = P(20f, 10f, 10f, -28f, V(12f, 12f, 22f), V(-22f, -46f, 32f), null, V(1f, -0.4f, 0f));

        public static WirePose Tell(PunchType t) => t switch
        {
            PunchType.Jab => JabTell, PunchType.Cross => CrossTell, PunchType.LeadHook => LeadHookTell, PunchType.RearHook => RearHookTell,
            PunchType.Uppercut => UppercutTell, PunchType.LeadBodyHook => LeadBodyTell, _ => RearBodyTell,
        };

        public static WirePose Out(PunchType t) => t switch
        {
            PunchType.Jab => JabOut, PunchType.Cross => CrossOut, PunchType.LeadHook => LeadHookOut, PunchType.RearHook => RearHookOut,
            PunchType.Uppercut => UppercutOut, PunchType.LeadBodyHook => LeadBodyOut, _ => RearBodyOut,
        };

        // Defences.
        public static readonly WirePose BlockHead = P(9f, 0f, 4f, 0f, V(17f, 22f, 18f), V(-17f, 22f, 17f), head: V(0f, -4f, -3f));
        public static readonly WirePose BlockBody = P(12f, 0f, 6f, 0f, V(14f, -14f, 16f), V(-14f, -16f, 16f), V(-0.4f, -1f, 0.2f), V(0.4f, -1f, 0.2f));
        public static readonly WirePose SlipLeft = P(10f, -22f, 8f, -6f, V(12f, 12f, 26f), V(-13f, 8f, 24f));
        public static readonly WirePose SlipRight = P(10f, 22f, 8f, 8f, V(12f, 12f, 26f), V(-13f, 8f, 24f));
        public static readonly WirePose Duck = P(34f, 0f, 16f, 0f, V(13f, 18f, 22f), V(-14f, 16f, 20f), head: V(0f, -4f, 2f));
        public static readonly WirePose StepBack = P(4f, 0f, -12f, 0f, V(12f, 14f, 24f), V(-13f, 12f, 22f));

        public static WirePose Defense(Defense d, bool bodyShot, bool slipToLeft) => d switch
        {
            Coachbots.Punch.Defense.Block => bodyShot ? BlockBody : BlockHead,
            Coachbots.Punch.Defense.Slip => slipToLeft ? SlipLeft : SlipRight,
            Coachbots.Punch.Defense.Duck => Duck,
            Coachbots.Punch.Defense.StepBack => StepBack,
            _ => GuardNormal,
        };

        // Everything else.
        /// <summary>Head snapped back; Head.X is set by the side that was hit.</summary>
        public static readonly WirePose Hurt = P(10f, 0f, -8f, 0f, V(9f, -8f, 22f), V(-10f, -10f, 20f), head: V(0f, 4f, -12f));
        public static readonly WirePose Clinch = P(8f, 0f, 18f, 0f, V(24f, -4f, 52f), V(-24f, -4f, 52f), V(-1f, -0.3f, 0f), V(1f, -0.3f, 0f));
        /// <summary>How high the corner stool's seat is.</summary>
        public const float StoolHeight = 40f;
        /// <summary>On the stool between rounds: hips on the seat, gloves resting on the thighs, head a little down.</summary>
        public static readonly WirePose Sit = SitPose();
        private static WirePose SitPose()
        {
            WirePose p = P(HipDropToSit, 0f, 8f, 0f, V(11f, -50f, 26f), V(-11f, -50f, 26f), head: V(0f, -3f, 3f));
            p.Sit = 1f;
            return p;
        }
        private const float HipDropToSit = 52f;
        public static readonly WirePose Down = P(0f, 0f, 0f, 0f, V(-6f, -40f, 2f), V(6f, -40f, 2f), head: V(0f, 0f, -4f), pitch: -82f);

        /// <summary>On one knee, a glove on the other: halfway back up.</summary>
        public static readonly WirePose Kneel = KneelPose(1f, 12f, V(8f, -16f, 34f), V(-8f, -42f, 18f), V(0f, -2f, 4f));
        /// <summary>Folded over a shot to the body: on both knees, gloves on the canvas, head hanging.</summary>
        public static readonly WirePose Crumple = KneelPose(2f, 130f, V(2f, -60f, 6f), V(-2f, -60f, 6f), V(0f, -12f, 4f));
        private static WirePose KneelPose(float kneel, float lean, V3 left, V3 right, V3 head)
        {
            WirePose p = P(52f, 0f, lean, 0f, left, right, head: head);
            p.Kneel = kneel;
            return p;
        }
        /// <summary>It's over and he won: both gloves up.</summary>
        public static readonly WirePose Won = P(3f, 0f, -2f, 0f, V(-12f, 55f, 8f), V(12f, 55f, 8f), V(-1f, 0.1f, 0.2f), V(1f, 0.1f, 0.2f), V(0f, 2f, -3f));
        /// <summary>It's over and he lost on his feet: hands down, head down.</summary>
        public static readonly WirePose Lost = P(13f, 0f, 15f, 0f, V(4f, -56f, 12f), V(-4f, -56f, 12f), head: V(0f, -8f, 8f));

        /// <summary>Every named pose, for the checks.</summary>
        public static (string name, WirePose pose)[] All => new[]
        {
            ("guard normal", GuardNormal), ("guard high", GuardHigh), ("guard low", GuardLow),
            ("jab tell", JabTell), ("jab out", JabOut), ("cross tell", CrossTell), ("cross out", CrossOut),
            ("lead hook tell", LeadHookTell), ("lead hook out", LeadHookOut), ("rear hook tell", RearHookTell), ("rear hook out", RearHookOut),
            ("uppercut tell", UppercutTell), ("uppercut out", UppercutOut), ("lead body tell", LeadBodyTell), ("lead body out", LeadBodyOut),
            ("rear body tell", RearBodyTell), ("rear body out", RearBodyOut),
            ("block head", BlockHead), ("block body", BlockBody), ("slip left", SlipLeft), ("slip right", SlipRight), ("duck", Duck), ("step back", StepBack),
            ("hurt", Hurt), ("clinch", Clinch), ("down", Down), ("sit", Sit), ("kneel", Kneel), ("crumple", Crumple), ("won", Won), ("lost", Lost),
        };
    }

    public enum Joint { Pelvis, Chest, Neck, Head, ShoulderL, ElbowL, GloveL, ShoulderR, ElbowR, GloveR, HipL, KneeL, FootL, HipR, KneeR, FootR, Count }

    /// <summary>Turns a pose into joint positions in the fighter's frame. Pure geometry.</summary>
    public static class WireSkeleton
    {
        public const float UpperArm = 33f, Forearm = 31f, Thigh = 52f, Shin = 50f;
        public const float HipHeight = 100f, ChestRise = 46f;

        /// <summary>Where the feet stand under him, in his frame.</summary>
        public static readonly V3 LeadFoot = new V3(-15f, 0f, 17f), RearFoot = new V3(16f, 0f, -17f);

        /// <summary>The shoulder in the fighter's frame for this pose.</summary>
        public static V3 Shoulder(in WirePose p, bool left)
        {
            V3 chest = Chest(p);
            V3 b = left ? new V3(-25f, 12f, 3f) : new V3(25f, 12f, -3f);
            float a = p.Twist * MathF.PI / 180f, c = MathF.Cos(a), s = MathF.Sin(a);
            return chest + new V3(b.X * c + b.Z * s, b.Y, -b.X * s + b.Z * c);
        }

        private static V3 Pelvis(in WirePose p) => new V3(p.LeanSide * 0.3f, HipHeight - p.Crouch, p.LeanFwd * 0.2f);
        private static V3 Chest(in WirePose p) => Pelvis(p) + new V3(p.LeanSide * 0.7f, ChestRise, p.LeanFwd * 0.8f).Normalized * ChestRise;

        /// <summary>Fills <paramref name="j"/> (Joint.Count long) with the pose's joints in the fighter's frame.</summary>
        public static void Solve(in WirePose p, V3[] j)
        {
            V3 pelvis = Pelvis(p), chest = Chest(p);
            V3 spine = (chest - pelvis).Normalized;
            j[(int)Joint.Pelvis] = pelvis;
            j[(int)Joint.Chest] = chest;
            j[(int)Joint.Neck] = chest + spine * 15f;
            j[(int)Joint.Head] = chest + spine * 32f + new V3(0f, 0f, 3f) + p.Head;

            V3 sl = Shoulder(p, true), sr = Shoulder(p, false);
            j[(int)Joint.ShoulderL] = sl; j[(int)Joint.ShoulderR] = sr;
            TwoBone(sl, sl + p.GloveL, p.PoleL, UpperArm, Forearm, out j[(int)Joint.ElbowL], out j[(int)Joint.GloveL]);
            TwoBone(sr, sr + p.GloveR, p.PoleR, UpperArm, Forearm, out j[(int)Joint.ElbowR], out j[(int)Joint.GloveR]);

            V3 hl = pelvis + new V3(-11f, -4f, 0f), hr = pelvis + new V3(11f, -4f, 0f);
            V3 fl = V3.Lerp(LeadFoot, new V3(-20f, 0f, 44f), p.Sit), fr = V3.Lerp(RearFoot, new V3(20f, 0f, 44f), p.Sit);
            if (p.Kneel > 0f)
            {
                // A knee is on the canvas when its foot is behind the hips.
                float k = MathF.Min(p.Kneel, 1f), behind = pelvis.Z - 24f;
                fl = V3.Lerp(V3.Lerp(fl, new V3(-15f, 0f, 38f), k), new V3(-16f, 4f, behind), MathF.Max(0f, p.Kneel - 1f));
                fr = V3.Lerp(fr, new V3(16f, 4f, behind), k);
            }
            j[(int)Joint.HipL] = hl; j[(int)Joint.HipR] = hr;
            TwoBone(hl, fl, new V3(-0.2f, 0f, 1f), Thigh, Shin, out j[(int)Joint.KneeL], out j[(int)Joint.FootL]);
            TwoBone(hr, fr, new V3(0.2f, 0f, 1f), Thigh, Shin, out j[(int)Joint.KneeR], out j[(int)Joint.FootR]);

            if (p.Pitch != 0f)
            {
                // Tip the whole body over around the feet (falling down).
                float a = p.Pitch * MathF.PI / 180f, c = MathF.Cos(a), s = MathF.Sin(a);
                float lowest = float.MaxValue;
                for (int i = 0; i < (int)Joint.Count; i++)
                {
                    V3 v = j[i];
                    j[i] = new V3(v.X, v.Y * c - v.Z * s, v.Y * s + v.Z * c);
                    lowest = MathF.Min(lowest, j[i].Y);
                }
                // Lift the whole body so nothing sinks through the canvas (moving every joint keeps the bones whole).
                if (lowest < 4f) for (int i = 0; i < (int)Joint.Count; i++) j[i] = j[i] + V3.Up * (4f - lowest);
            }
        }

        /// <summary>
        /// Two-bone IK: the middle joint for a chain from <paramref name="root"/> toward <paramref name="target"/>,
        /// bending toward <paramref name="pole"/>. A target out of reach is pulled in along the line (the arm straightens).
        /// </summary>
        public static void TwoBone(V3 root, V3 target, V3 pole, float l1, float l2, out V3 mid, out V3 end)
        {
            V3 to = target - root;
            float d = to.Length;
            V3 dir = to.Normalized;
            d = Math.Clamp(d, MathF.Abs(l1 - l2) + 0.5f, l1 + l2 - 0.01f);
            end = root + dir * d;
            float a = (l1 * l1 - l2 * l2 + d * d) / (2f * d);
            float h = MathF.Sqrt(MathF.Max(0f, l1 * l1 - a * a));
            V3 bend = pole - dir * V3.Dot(pole, dir);
            if (bend.Length < 1e-3f) bend = V3.Cross(dir, new V3(1f, 0f, 0f));
            mid = root + dir * a + bend.Normalized * h;
        }

        /// <summary>How far a pose's glove target is from its shoulder (for the reach checks).</summary>
        public static float Reach(in WirePose p, bool left) => (left ? p.GloveL : p.GloveR).Length;
    }
}
