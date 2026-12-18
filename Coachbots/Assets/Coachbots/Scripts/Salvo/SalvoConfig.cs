using Coachbots.Api;

namespace Coachbots.Salvo
{
    /// <summary>
    /// Every SALVO tunable. Values marked "doc" are the designer's placeholders from SALVO_DESIGN.md; the rest are step-1
    /// starting values (flagged in the design doc's "Step 1 notes"). Units: distance in map units, time in seconds,
    /// angles in degrees (0 = right, 90 = straight up), power in percent.
    /// </summary>
    [System.Serializable]
    public sealed partial class SalvoConfig
    {
        /// <summary>The code's defaults below, then the settings in force (Unity's SALVO Settings asset, the server's settings file, or the connected server's): see GameSettings.</summary>
        public SalvoConfig() { Coachbots.Settings.GameSettings.Salvo.ApplyTo(this); }

        // ------------------------------------------------------------ map
        /// <summary>Map width (doc: 2,400). One terrain column per unit.</summary>
        public int MapWidth = 2400;
        /// <summary>Map height (doc: 900). Only the sides end a shell: shells may fly above the top and come back.</summary>
        public float MapHeight = 900f;
        /// <summary>Average ground height of a generated map.</summary>
        public float TerrainBase = 300f;
        /// <summary>Generated ground never goes below / above these.</summary>
        public float TerrainMin = 80f;
        public float TerrainMax = 700f;
        /// <summary>Hill amplitudes of the four layered waves, broadest first (each is scaled by a seeded 0.6-1.0).</summary>
        public float HillAmplitude1 = 130f, HillAmplitude2 = 70f, HillAmplitude3 = 30f, HillAmplitude4 = 10f;
        /// <summary>Half-width of the flat pad levelled under each cannon at the start.</summary>
        public float PadHalfWidth = 20f;
        /// <summary>Placement prefers spots whose average slope across the pad is below this (rise over run).</summary>
        public float MaxStartSlope = 0.6f;

        // ------------------------------------------------------------ cannons
        /// <summary>2 to 6 cannons (doc).</summary>
        public int MinCannons = 2, MaxCannons = 6;
        /// <summary>Minimum distance between cannons (doc: 300).</summary>
        public float MinCannonSpacing = 300f;
        /// <summary>No cannon closer than this to either side of the map.</summary>
        public float EdgeMargin = 100f;
        /// <summary>Cannon health (doc: 100).</summary>
        public float CannonHealth = 100f;
        /// <summary>The cannon is a circle of this radius sitting on the ground; its centre is the barrel pivot.</summary>
        public float CannonRadius = 10f;
        /// <summary>Shells leave from the barrel tip, this far from the pivot.</summary>
        public float BarrelLength = 20f;
        /// <summary>Light / heavy shield points (doc: 30 / 60). Shields come from the shop in step 2; for now set by setup.</summary>
        public float LightShield = 30f, HeavyShield = 60f;
        /// <summary>Fall damage per unit fallen (doc: 2 per 10 units) and its cap (doc: 30). None with a parachute.</summary>
        public float FallDamagePerUnit = 0.2f, FallDamageMax = 30f;
        /// <summary>Drops shorter than this are a settle, not a fall: no damage, no event, no parachute used.</summary>
        public float FallIgnoreBelow = 2f;
        /// <summary>A cannon is buried when the ground above its base is at least this deep (default: the cannon's full height).</summary>
        public float BuryDepth = 20f;

        // ------------------------------------------------------------ shots
        /// <summary>Simulation ticks per second.</summary>
        public int TickRate = 60;
        /// <summary>Downward acceleration of shells.</summary>
        public float Gravity = 300f;
        /// <summary>Launch speed at 100% power. With Gravity 300 a 45-degree full-power shot carries about 2,400 on flat ground.</summary>
        public float MaxShellSpeed = 850f;
        /// <summary>Wind range (doc: -10 to +10), rolled fresh each volley. Positive blows right.</summary>
        public float WindMin = -10f, WindMax = 10f;
        /// <summary>Horizontal acceleration per point of wind.</summary>
        public float WindAccelPerUnit = 4f;
        /// <summary>A volley still running after this many seconds drops its remaining shells (a safety net; normal shots land in under 10 s).</summary>
        public float MaxVolleySeconds = 30f;
        /// <summary>The round ends after this many volleys; most health left wins, a tie is a draw.</summary>
        public int TurnLimit = 50;

        /// <summary>Basic shell: damage at the centre and blast radius (doc: 30 / 40). Damage falls off linearly to 0 at the edge.</summary>
        public float BasicDamage = 30f, BasicRadius = 40f;
        /// <summary>Heavy shell (doc: 2x radius, 1.3x damage).</summary>
        public float HeavyRadiusMult = 2f, HeavyDamageMult = 1.3f;
        /// <summary>Nuke, the big-blast shell (doc: 4x radius, 2x damage).</summary>
        public float NukeRadiusMult = 4f, NukeDamageMult = 2f;
        /// <summary>Cluster: bomblets made at the top of the arc (doc: 5, 15 damage, 25 radius).</summary>
        public int ClusterBomblets = 5;
        public float BombletDamage = 15f, BombletRadius = 25f;
        /// <summary>Sideways speed between neighbouring bomblets when a cluster splits.</summary>
        public float ClusterSpread = 30f;
        /// <summary>Radius of the mound a dirt ball piles where it lands. No damage.</summary>
        public float DirtBallRadius = 50f;
        /// <summary>Dirt wall: gap from the cannon centre, thickness, and height above the cannon's base.</summary>
        public float WallGap = 22f, WallWidth = 14f, WallHeight = 50f;
        /// <summary>Repair kit health (doc: +25), capped at full health.</summary>
        public float RepairAmount = 25f;
        /// <summary>Digout clears dirt down to the cannon's base within this distance of its centre.</summary>
        public float DigoutRadius = 30f;
        /// <summary>Dirt a buried cannon's own basic shell blows off the top of it, within the digout's radius; a bigger shell
        /// blows off more, in step with its blast. A dirt ball takes off none.</summary>
        public float SmotherDig = 20f;

        public float SmotherDepth(SalvoItem item) =>
            item == SalvoItem.DirtBall ? 0f : SmotherDig * System.MathF.Max(1f, BlastRadius(item) / BasicRadius);

        public float TickSeconds => 1f / TickRate;

        /// <summary>Blast radius of a shot item (0 for non-shots).</summary>
        public float BlastRadius(SalvoItem item)
        {
            switch (item)
            {
                case SalvoItem.Basic: return BasicRadius;
                case SalvoItem.Heavy: return BasicRadius * HeavyRadiusMult;
                case SalvoItem.Nuke: return BasicRadius * NukeRadiusMult;
                case SalvoItem.Cluster: return BombletRadius;
                case SalvoItem.DirtBall: return DirtBallRadius;
                default: return 0f;
            }
        }

        /// <summary>Centre damage of a shot item (0 for dirt and non-shots).</summary>
        public float BlastDamage(SalvoItem item)
        {
            switch (item)
            {
                case SalvoItem.Basic: return BasicDamage;
                case SalvoItem.Heavy: return BasicDamage * HeavyDamageMult;
                case SalvoItem.Nuke: return BasicDamage * NukeDamageMult;
                case SalvoItem.Cluster: return BombletDamage;
                default: return 0f;
            }
        }
    }
}
