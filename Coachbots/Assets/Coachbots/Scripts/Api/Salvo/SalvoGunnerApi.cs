using System.Collections.Generic;

namespace Coachbots.Api
{
    // ==================================================================================================================
    // SALVO computer gunners. A gunner aims one cannon in the turn-based artillery mode: once per volley it reads the
    // battlefield and returns an angle, a power and what to fire. It never sees the other cannons' orders, and it gets
    // no physics formulas: it learns from where its own shells came down.
    // ==================================================================================================================

    /// <summary>What a cannon uses in a volley (a shot or an action), and everything sold in the shop.</summary>
    public enum SalvoItem
    {
        /// <summary>Basic shell: always available, unlimited, free.</summary>
        Basic,
        /// <summary>Heavy shell: twice the blast radius, 1.3x damage.</summary>
        Heavy,
        /// <summary>Nuke: a huge blast (4x radius, 2x damage). Expensive.</summary>
        Nuke,
        /// <summary>Cluster shell: splits into 5 smaller bomblets at the top of its arc.</summary>
        Cluster,
        /// <summary>Dirt ball: piles a mound where it lands instead of digging a crater. Can bury a cannon.</summary>
        DirtBall,
        /// <summary>Action: raises a short dirt wall beside your cannon, on the side your angle points (90 or less = right).</summary>
        DirtWall,
        /// <summary>Action: restores some health instead of firing.</summary>
        RepairKit,
        /// <summary>Action: clears the dirt burying your cannon. While buried, your shells burst in the dirt over you and only blow some of it off.</summary>
        Digout,
        /// <summary>Shop only: no fall damage the next time the ground under you is blown away (used up by that fall).</summary>
        Parachute,
        /// <summary>Shop only: a light shield for the next round, absorbing damage before health.</summary>
        LightShield,
        /// <summary>Shop only: a heavy shield for the next round.</summary>
        HeavyShield,
    }

    public static class SalvoItems
    {
        public const int Count = 11;

        /// <summary>True for items that launch a shell.</summary>
        public static bool IsShot(SalvoItem item) => item >= SalvoItem.Basic && item <= SalvoItem.DirtBall;

        /// <summary>True for items a volley order can use (shots and actions). Parachutes and shields work by themselves.</summary>
        public static bool IsOrderable(SalvoItem item) => item >= SalvoItem.Basic && item <= SalvoItem.Digout;
    }

    /// <summary>One cannon's order for a volley. Default (or <see cref="Skip"/>) fires nothing.</summary>
    public struct SalvoOrder
    {
        /// <summary>False = skip this volley.</summary>
        public bool Fire;
        /// <summary>0-180 degrees: 0 = straight right, 90 = straight up, 180 = straight left. Clamped.</summary>
        public float Angle;
        /// <summary>0-100 percent. Clamped.</summary>
        public float Power;
        public SalvoItem Item;

        public static readonly SalvoOrder Skip = default;

        public static SalvoOrder Shot(float angle, float power, SalvoItem item = SalvoItem.Basic) =>
            new SalvoOrder { Fire = true, Angle = angle, Power = power, Item = item };

        /// <summary>An action (repair kit, digout, dirt wall). The angle only matters for the wall's side.</summary>
        public static SalvoOrder Use(SalvoItem item, float angle = 90f) => new SalvoOrder { Fire = true, Angle = angle, Item = item };

        public override string ToString() => Fire ? $"{Item} {Angle:0.#}deg {Power:0.#}%" : "skip";
    }

    /// <summary>
    /// A SALVO computer gunner. The game calls OnRoundStart at the start of each round, then OnVolley once per volley
    /// while your cannon stands. Return <see cref="SalvoOrder.Skip"/> to hold fire. A gunner that throws or runs past
    /// its operation budget skips that volley.
    /// </summary>
    public interface ISalvoGunner
    {
        void OnRoundStart(SalvoRoundInfo info);
        SalvoOrder OnVolley(ISalvoView view);
    }

    /// <summary>Optional: implement this too to shop between rounds. Gunners that don't buy nothing.</summary>
    public interface ISalvoShopper
    {
        void OnShop(ISalvoShop shop);
    }

    /// <summary>A cannon as everyone can see it.</summary>
    public readonly struct SalvoCannonView
    {
        public readonly int Index;
        public readonly int Team;
        /// <summary>Horizontal position of the cannon's centre. Cannons never move sideways.</summary>
        public readonly float X;
        /// <summary>Height of the cannon's base (it drops when the ground under it is blown away).</summary>
        public readonly float Y;
        public readonly float Health;
        public readonly float MaxHealth;
        public readonly float Shield;
        public readonly bool Alive;
        public readonly bool Buried;

        public SalvoCannonView(int index, int team, float x, float y, float health, float maxHealth, float shield, bool alive, bool buried)
        {
            Index = index; Team = team; X = x; Y = y; Health = health; MaxHealth = maxHealth; Shield = shield; Alive = alive; Buried = buried;
        }
    }

    public enum SalvoShotOutcome
    {
        /// <summary>It came down (on the ground or a cannon) at Landing.</summary>
        Landed,
        /// <summary>It left the side of the map; Landing is where it crossed the edge.</summary>
        OffMap,
        /// <summary>Your cannon was buried, so the shell burst in the dirt over it.</summary>
        Smothered,
        /// <summary>It flew too long and was dropped (rare).</summary>
        TimedOut,
    }

    /// <summary>Where one of your own shots went.</summary>
    public readonly struct SalvoShotReport
    {
        public readonly int Turn;
        public readonly SalvoOrder Order;
        /// <summary>The wind that volley.</summary>
        public readonly float Wind;
        public readonly SalvoShotOutcome Outcome;
        /// <summary>Where it came down (for a cluster: where its first bomblet came down).</summary>
        public readonly Vec2 Landing;
        /// <summary>The cannon it struck directly, or -1.</summary>
        public readonly int DirectHit;

        public SalvoShotReport(int turn, SalvoOrder order, float wind, SalvoShotOutcome outcome, Vec2 landing, int directHit)
        {
            Turn = turn; Order = order; Wind = wind; Outcome = outcome; Landing = landing; DirectHit = directHit;
        }
    }

    /// <summary>Given at the start of each round.</summary>
    public sealed class SalvoRoundInfo
    {
        /// <summary>Your cannon's index.</summary>
        public int Me { get; }
        public int Team { get; }
        /// <summary>The round number in the series, from 1.</summary>
        public int Round { get; }
        public float MapWidth { get; }
        public float MapHeight { get; }
        /// <summary>The round ends after this many volleys.</summary>
        public int TurnLimit { get; }
        public IReadOnlyList<SalvoCannonView> Cannons { get; }

        public SalvoRoundInfo(int me, int team, int round, float mapWidth, float mapHeight, int turnLimit, IReadOnlyList<SalvoCannonView> cannons)
        {
            Me = me; Team = team; Round = round; MapWidth = mapWidth; MapHeight = mapHeight; TurnLimit = turnLimit; Cannons = cannons;
        }
    }

    /// <summary>What your gunner knows when a volley is called. A fresh snapshot each time.</summary>
    public interface ISalvoView
    {
        /// <summary>The volley number in this round, from 1.</summary>
        int Turn { get; }
        int Round { get; }
        /// <summary>This volley's wind, about -10 to +10. Positive blows shells to the right. New every volley.</summary>
        float Wind { get; }
        float MapWidth { get; }
        float MapHeight { get; }
        int TurnLimit { get; }

        SalvoCannonView Me { get; }
        /// <summary>Every cannon, indexed by Cannon.Index (including yours and the ones that are out).</summary>
        IReadOnlyList<SalvoCannonView> Cannons { get; }
        /// <summary>Ground height of every column, one per unit of width.</summary>
        IReadOnlyList<float> Terrain { get; }
        /// <summary>Ground height under x.</summary>
        float HeightAt(float x);

        /// <summary>How many of an item you hold (a very large number for the basic shell).</summary>
        int Count(SalvoItem item);
        int Parachutes { get; }
        /// <summary>Your own shots this round, oldest first.</summary>
        IReadOnlyList<SalvoShotReport> MyShots { get; }
        /// <summary>The enemy whose shot last hurt you this round, or -1.</summary>
        int LastHitBy { get; }
    }

    /// <summary>The shop, open between rounds (and before the first).</summary>
    public interface ISalvoShop
    {
        int Me { get; }
        /// <summary>The round about to start.</summary>
        int Round { get; }
        int Money { get; }
        /// <summary>Price of an item (0 for the basic shell, which can't be bought or run out).</summary>
        int Price(SalvoItem item);
        /// <summary>How many you hold; for shields, 1 if that tier is already bought for the coming round.</summary>
        int Count(SalvoItem item);
        /// <summary>Shield points you'll start the coming round with.</summary>
        float Shield { get; }
        /// <summary>Buys one. False (and nothing spent) if you can't afford it or it's not for sale.</summary>
        bool Buy(SalvoItem item);
    }
}
