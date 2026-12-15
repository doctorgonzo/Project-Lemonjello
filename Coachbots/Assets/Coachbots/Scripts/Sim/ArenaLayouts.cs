using System.Collections.Generic;

namespace Coachbots.Sim
{
    /// <summary>A named arena: cover blocks and where each robot starts. All arenas are 1600 x 900.</summary>
    public sealed class ArenaLayout
    {
        public string Name;
        public string Blurb;
        /// <summary>True for layouts still waiting on design sign-off.</summary>
        public bool Draft;
        public readonly List<CoverSpec> Cover = new List<CoverSpec>();
        public float Spawn0X = 200f, Spawn0Y = 450f, Spawn0Heading = 0f;
        public float Spawn1X = 1400f, Spawn1Y = 450f, Spawn1Heading = 180f;

        /// <summary>Copies this layout's cover and spawns onto a config.</summary>
        public void ApplyTo(ArenaConfig c)
        {
            c.Cover = new List<CoverSpec>();
            foreach (CoverSpec s in Cover) c.Cover.Add(new CoverSpec(s.MinX, s.MinY, s.MaxX, s.MaxY));
            c.CustomSpawns = true;
            c.Spawn0X = Spawn0X; c.Spawn0Y = Spawn0Y; c.Spawn0Heading = Spawn0Heading;
            c.Spawn1X = Spawn1X; c.Spawn1Y = Spawn1Y; c.Spawn1Heading = Spawn1Heading;
        }

        internal ArenaLayout Box(float minX, float minY, float maxX, float maxY)
        {
            Cover.Add(new CoverSpec(minX, minY, maxX, maxY));
            return this;
        }

        /// <summary>Adds the same box mirrored through the arena centre, so both sides get identical cover.</summary>
        internal ArenaLayout Pair(float minX, float minY, float maxX, float maxY)
        {
            Box(minX, minY, maxX, maxY);
            return Box(1600f - maxX, 900f - maxY, 1600f - minX, 900f - minY);
        }

        internal ArenaLayout Spawns(float x0, float y0, float h0)
        {
            // Robot 1 is robot 0 rotated 180 degrees about the centre: fair starts by construction.
            Spawn0X = x0; Spawn0Y = y0; Spawn0Heading = h0;
            Spawn1X = 1600f - x0; Spawn1Y = 900f - y0; Spawn1Heading = h0 + 180f;
            return this;
        }
    }

    /// <summary>
    /// The arena catalog, approved by the designer 2026-12-15. New proposals go in with Draft = true
    /// until signed off.
    /// </summary>
    public static class ArenaLayouts
    {
        /// <summary>A fresh copy of every arena. Callers that need it often should keep their own copy.</summary>
        public static IReadOnlyList<ArenaLayout> All => Build();

        private static List<ArenaLayout> Build()
        {
            var list = new List<ArenaLayout>();

            // The arena used so far: two offset pillars.
            list.Add(new ArenaLayout { Name = "Two Pillars", Blurb = "Two offset pillars mid-field. The original test arena." }
                .Box(700f, 560f, 780f, 750f).Box(820f, 150f, 900f, 340f));

            list.Add(new ArenaLayout { Name = "Crossroads", Blurb = "Four blocks make a plus-shaped killzone in the middle." }
                .Pair(560f, 520f, 740f, 720f).Pair(860f, 520f, 1040f, 720f));

            list.Add(new ArenaLayout { Name = "The Wall", Blurb = "A long centre wall. Fight over the top and bottom lanes." }
                .Box(770f, 250f, 830f, 650f).Pair(400f, 90f, 460f, 210f));

            list.Add(new ArenaLayout { Name = "Open Floor", Blurb = "Almost nothing to hide behind. Pure duel." }
                .Pair(380f, 200f, 420f, 240f).Pair(1180f, 200f, 1220f, 240f));

            list.Add(new ArenaLayout { Name = "Bunkers", Blurb = "Each side starts behind a shield wall, with one block in the middle." }
                .Pair(300f, 340f, 330f, 560f).Box(760f, 400f, 840f, 500f).Pair(560f, 120f, 640f, 200f));

            return list;
        }
    }
}
