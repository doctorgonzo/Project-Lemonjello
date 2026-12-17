using System;
using Coachbots.Api;

namespace Coachbots.Salvo
{
    /// <summary>How a cannon starts a round. SalvoSeries fills these from each player's purchases.</summary>
    public sealed class SalvoCannonSetup
    {
        public string Name = "";
        /// <summary>Team id; -1 = its own team (free-for-all).</summary>
        public int Team = -1;
        /// <summary>Starting shield points (0 = none; see SalvoConfig.LightShield / HeavyShield).</summary>
        public float Shield;
        public int Parachutes;
        /// <summary>Counts per item, indexed by (int)SalvoItem. The basic shell is unlimited whatever this says.</summary>
        public int[] Items = new int[SalvoItems.Count];

        public SalvoCannonSetup With(SalvoItem item, int count) { Items[(int)item] = count; return this; }
    }

    /// <summary>One cannon on the field.</summary>
    public sealed class SalvoCannon
    {
        public int Index { get; internal set; }
        public string Name { get; internal set; }
        public int Team { get; internal set; }
        /// <summary>Horizontal position of the centre. Cannons never move sideways.</summary>
        public float X { get; internal set; }
        /// <summary>Height of the cannon's base (where it rests on the ground).</summary>
        public float Y { get; internal set; }
        public float Health { get; internal set; }
        public float MaxHealth { get; internal set; }
        public float Shield { get; internal set; }
        public int Parachutes { get; internal set; }
        public bool Buried { get; internal set; }
        public bool Alive { get; internal set; } = true;
        /// <summary>The last order it carried out (fired shots and actions; skips leave it unchanged).</summary>
        public SalvoOrder LastOrder { get; internal set; }
        /// <summary>Health and shield damage it has dealt to other cannons (for step-2 money).</summary>
        public float DamageDealt { get; internal set; }
        public int Kills { get; internal set; }

        internal readonly int[] Items = new int[SalvoItems.Count];

        /// <summary>How many of an item it holds (int.MaxValue for the basic shell).</summary>
        public int Count(SalvoItem item) => item == SalvoItem.Basic ? int.MaxValue : Items[(int)item];

        internal float Radius;
        /// <summary>The barrel pivot / body centre.</summary>
        public Vec2 Centre => new Vec2(X, Y + Radius);

        public override string ToString() => $"C{Index} {Name} at ({X:0},{Y:0}) hp {Health:0.#} sh {Shield:0.#}{(Buried ? " buried" : "")}{(Alive ? "" : " OUT")}";
    }

    /// <summary>A shell in flight.</summary>
    public sealed class SalvoShell
    {
        public int Id { get; internal set; }
        public int Owner { get; internal set; }
        /// <summary>What it does on impact (a split cluster's bomblets carry SalvoItem.Cluster with IsBomblet set).</summary>
        public SalvoItem Item { get; internal set; }
        public bool IsBomblet { get; internal set; }
        /// <summary>The id of the shell that was launched (a bomblet carries its cluster's id; others their own).</summary>
        public int Origin { get; internal set; }
        public Vec2 Position { get; internal set; }
        public Vec2 Velocity { get; internal set; }
    }

    /// <summary>How a round ended.</summary>
    public sealed class SalvoResult
    {
        public bool Draw;
        /// <summary>The winning team, or -1 for a draw.</summary>
        public int WinnerTeam = -1;
        /// <summary>The cannons still standing at the end.</summary>
        public int[] Survivors = Array.Empty<int>();
        /// <summary>"last standing", "all out", or "turn limit".</summary>
        public string Reason = "";
        public int Turns;

        public override string ToString() => Draw ? $"draw ({Reason}, turn {Turns})" : $"team {WinnerTeam} wins ({Reason}, turn {Turns})";
    }
}
