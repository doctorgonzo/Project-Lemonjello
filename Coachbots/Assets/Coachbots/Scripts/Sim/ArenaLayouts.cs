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
    /// The arena catalog, approved by the designer 2026-12-15 (first five) and 2026-12-17 (next five). New proposals go in with Draft = true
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

            // Added 2026-12-17 (designer signed off all five the same day): denser, more varied cover. Every gap a robot should use is at least 90 wide
            // (a robot needs 76 to route through); smaller gaps are closed off on purpose, by touching boxes.

            list.Add(new ArenaLayout { Name = "Switchback", Blurb = "Baffles off the top and bottom walls force an S-shaped route. Every corner is an ambush." }
                .Pair(440f, 0f, 480f, 560f).Pair(480f, 520f, 590f, 560f)   // baffle hanging from the wall, foot pointing inward
                .Pair(780f, 0f, 820f, 250f)                                 // centre stubs, top and bottom
                .Pair(250f, 700f, 320f, 750f)                               // crate in the home lane
                .Pair(620f, 690f, 690f, 740f));                             // crate in the underpass

            list.Add(new ArenaLayout { Name = "Scrapyard", Blurb = "Fifteen small crates of mixed sizes. Lots of peeks, nothing to sit behind for long." }
                .Pair(330f, 170f, 390f, 220f).Pair(310f, 640f, 350f, 720f).Pair(470f, 380f, 560f, 420f)
                .Pair(560f, 110f, 600f, 190f).Pair(620f, 560f, 720f, 600f).Pair(690f, 250f, 730f, 330f)
                .Pair(440f, 770f, 520f, 800f).Box(770f, 420f, 830f, 480f));

            list.Add(new ArenaLayout { Name = "Hourglass", Blurb = "Two huge blocks pinch the middle into one channel. Approach walls and lips cover the way in." }
                .Pair(660f, 0f, 940f, 230f).Pair(660f, 230f, 700f, 300f)   // centre block with a lip off one edge
                .Box(780f, 420f, 820f, 480f)                                // post in the channel
                .Pair(400f, 140f, 450f, 330f).Pair(400f, 570f, 450f, 760f) // approach walls
                .Pair(540f, 430f, 580f, 470f));                             // crate in front of the channel

            list.Add(new ArenaLayout { Name = "Pinwheel", Blurb = "Four hooked walls swirl round a hub. Each hook hides a pocket facing the centre." }
                .Pair(500f, 230f, 760f, 270f).Pair(500f, 270f, 540f, 380f)    // flat arm, hook off its outer end
                .Pair(1000f, 130f, 1040f, 390f).Pair(890f, 130f, 1000f, 170f) // upright arm, hook off its outer end
                .Box(770f, 430f, 830f, 470f)                                  // hub
                .Pair(260f, 140f, 320f, 200f).Pair(330f, 600f, 380f, 650f));  // corner crates

            list.Add(new ArenaLayout { Name = "Colonnade", Blurb = "A grid of pillars, thin at the edges and fat in the middle. Sightlines open and shut as you move." }
                .Pair(430f, 180f, 460f, 210f).Pair(430f, 690f, 460f, 720f).Pair(420f, 430f, 470f, 470f)
                .Pair(610f, 160f, 670f, 230f).Pair(610f, 670f, 670f, 740f).Pair(590f, 420f, 670f, 480f)
                .Box(760f, 170f, 840f, 250f).Box(760f, 650f, 840f, 730f).Box(760f, 415f, 840f, 485f));

            return list;
        }
    }
}
