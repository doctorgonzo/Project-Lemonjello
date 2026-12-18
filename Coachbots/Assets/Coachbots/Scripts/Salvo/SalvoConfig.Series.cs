namespace Coachbots.Salvo
{
    /// <summary>Series, money and shop tunables (step 2). Prices and earnings are the design doc's placeholders.</summary>
    public sealed partial class SalvoConfig
    {
        /// <summary>Rounds in a series: first to BestOf/2+1 round wins (doc: the host chooses, like the arena's BEST OF).</summary>
        public int BestOf = 1;

        /// <summary>Money each player starts the series with (doc: $1,000).</summary>
        public int StartingMoney = 1000;
        /// <summary>Earnings (doc): per point of damage dealt to enemies, per kill, for surviving the round.</summary>
        public int MoneyPerDamage = 10, MoneyPerKill = 500, MoneySurvival = 300;

        /// <summary>Shop prices (doc).</summary>
        public int PriceHeavy = 600, PriceNuke = 2500, PriceCluster = 900, PriceDirtBall = 400, PriceDirtWall = 500,
            PriceLightShield = 700, PriceHeavyShield = 1400, PriceRepairKit = 800, PriceParachute = 300, PriceDigout = 250;

        /// <summary>Most of any one item a player can hold.</summary>
        public int MaxStack = 20;

        /// <summary>Volley shot clock (15 s: the designer raised it from the doc's 10 s on 2026-12-17) and how long the volley waits after it for translations still coming back (doc: 4 s).</summary>
        public float ShotClockSeconds = 15f, TranslationGraceSeconds = 4f;

        /// <summary>Online only: how long the shop stays open between rounds (players who press READY end it sooner), and the pause after a volley lands before the next clock.</summary>
        public float ShopSeconds = 30f, AfterVolleySeconds = 1.5f;

        /// <summary>Once every standing player's order is in, the volley fires after this many quiet seconds instead of waiting out the clock (designer 2026-12-18; the 2 s is mine: time to add one more thing).</summary>
        public float OrdersInSeconds = 2f;
        /// <summary>How long the round's result stays up before the shop or the final results (on top of the pause after a volley).</summary>
        public float RoundOverSeconds = 2.5f;

        /// <summary>Operation budgets for sandboxed gunners: per OnVolley, per OnRoundStart, per OnShop.</summary>
        public long GunnerVolleyBudget = 2_000_000, GunnerStartBudget = 2_000_000, GunnerShopBudget = 500_000;

        /// <summary>Price of an item; 0 = not for sale (the basic shell).</summary>
        public int Price(Coachbots.Api.SalvoItem item)
        {
            switch (item)
            {
                case Coachbots.Api.SalvoItem.Heavy: return PriceHeavy;
                case Coachbots.Api.SalvoItem.Nuke: return PriceNuke;
                case Coachbots.Api.SalvoItem.Cluster: return PriceCluster;
                case Coachbots.Api.SalvoItem.DirtBall: return PriceDirtBall;
                case Coachbots.Api.SalvoItem.DirtWall: return PriceDirtWall;
                case Coachbots.Api.SalvoItem.RepairKit: return PriceRepairKit;
                case Coachbots.Api.SalvoItem.Digout: return PriceDigout;
                case Coachbots.Api.SalvoItem.Parachute: return PriceParachute;
                case Coachbots.Api.SalvoItem.LightShield: return PriceLightShield;
                case Coachbots.Api.SalvoItem.HeavyShield: return PriceHeavyShield;
                default: return 0;
            }
        }
    }
}
