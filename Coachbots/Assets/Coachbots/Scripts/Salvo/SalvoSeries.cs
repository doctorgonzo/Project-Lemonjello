using System;
using System.Collections.Generic;
using Coachbots.Api;

namespace Coachbots.Salvo
{
    /// <summary>A player in a series: a cannon each round, plus the money and items that carry between rounds.</summary>
    public sealed class SalvoPlayer
    {
        public string Name = "";
        /// <summary>Team id; -1 for all players = free-for-all.</summary>
        public int Team = -1;
        /// <summary>The computer gunner aiming this cannon, or null for a human whose orders come from outside.</summary>
        public ISalvoGunner Gunner;
        /// <summary>A human player's AI gunner (picked before the match). Ignored for computer players.</summary>
        public SalvoGunnerPersonality Personality;

        public int Index { get; internal set; }
        public int Money { get; internal set; }
        /// <summary>Rounds won by this player's team.</summary>
        public int Wins { get; internal set; }
        /// <summary>Shield points bought for the coming round.</summary>
        public float PendingShield { get; internal set; }
        public bool IsComputer => Gunner != null;
        /// <summary>What the last finished round paid: for damage, kills and surviving.</summary>
        public int PaidDamage { get; internal set; }
        public int PaidKills { get; internal set; }
        public int PaidSurvival { get; internal set; }
        /// <summary>Totals over the series: damage dealt to enemies, cannons knocked out, shots fired and shots that hurt an enemy.</summary>
        public float Damage { get; internal set; }
        public int Kills { get; internal set; }
        public int Shots { get; internal set; }
        public int Hits { get; internal set; }

        internal readonly int[] Items = new int[SalvoItems.Count];

        /// <summary>Items held between rounds (during a round they're on the cannon: see SalvoCannon.Count).</summary>
        public int Count(SalvoItem item) => item == SalvoItem.Basic ? int.MaxValue : Items[(int)item];
    }

    public enum SalvoSeriesPhase { Shop, Playing, Over }

    public enum SalvoSeriesEventType
    {
        /// <summary>A round began. Amount = its map seed.</summary>
        RoundStarted,
        /// <summary>Player bought Item for Amount.</summary>
        Bought,
        /// <summary>Player earned Amount at the end of a round. Text = the breakdown.</summary>
        Earned,
        /// <summary>Team (in Amount) won the round.</summary>
        RoundWon,
        RoundDrawn,
        /// <summary>The series is over. Text = the result.</summary>
        SeriesOver,
        /// <summary>Player's computer gunner threw or ran out of budget. Text = what went wrong and where; that call did nothing.</summary>
        GunnerError,
    }

    public sealed class SalvoSeriesEvent
    {
        public int Round;
        public SalvoSeriesEventType Type;
        public int Player = -1;
        public SalvoItem Item;
        public int Amount;
        public string Text;

        public override string ToString()
        {
            switch (Type)
            {
                case SalvoSeriesEventType.RoundStarted: return $"R{Round} round {Round} started (map seed {Amount})";
                case SalvoSeriesEventType.Bought: return $"R{Round} P{Player} bought {Item} for ${Amount}";
                case SalvoSeriesEventType.Earned: return $"R{Round} P{Player} earned ${Amount} ({Text})";
                case SalvoSeriesEventType.RoundWon: return $"R{Round} team {Amount} won the round";
                case SalvoSeriesEventType.RoundDrawn: return $"R{Round} round drawn";
                case SalvoSeriesEventType.SeriesOver: return $"R{Round} SERIES OVER: {Text}";
                case SalvoSeriesEventType.GunnerError: return $"R{Round} P{Player} gunner error: {Text}";
                default: return $"R{Round} {Type}";
            }
        }
    }

    /// <summary>
    /// A SALVO series: shop, round, shop, round... until a team has won BestOf/2+1 rounds (or BestOf rounds are
    /// played). Computer gunners aim themselves; human players' orders are passed in to each volley.
    ///
    /// All-computer and headless: <see cref="RunToEnd"/>. Driven by a host: <see cref="Buy"/> during the shop,
    /// <see cref="RunComputerShopping"/>, <see cref="StartRound"/>, then <see cref="PlayVolley"/> (or
    /// <see cref="BeginVolley"/> + <see cref="Step"/>) until the phase leaves Playing.
    /// </summary>
    public sealed class SalvoSeries
    {
        private readonly SalvoConfig _cfg;
        private readonly SalvoRandom _rng;
        private readonly SalvoPlayer[] _players;
        private readonly List<SalvoSeriesEvent> _events = new List<SalvoSeriesEvent>();
        private readonly List<SalvoResult> _results = new List<SalvoResult>();
        private List<SalvoShotReport>[] _shots;
        private SalvoOrder[] _orders;
        private int _volleyFirstEvent;
        private float _volleyWind;
        private int _volleyTurn;
        private bool _volleyOpen;

        public SalvoConfig Config => _cfg;
        public IReadOnlyList<SalvoPlayer> Players => _players;
        public IReadOnlyList<SalvoSeriesEvent> Events => _events;
        /// <summary>Every finished round's result, in order.</summary>
        public IReadOnlyList<SalvoResult> RoundResults => _results;
        /// <summary>The round being played, or about to be (shop), from 1.</summary>
        public int Round { get; private set; } = 1;
        public SalvoSeriesPhase Phase { get; private set; } = SalvoSeriesPhase.Shop;
        /// <summary>The current round's match (or the last one played); null before the first round.</summary>
        public SalvoMatch Match { get; private set; }
        /// <summary>The current (or last) round's map seed and cannon setups: with the config, enough to rebuild its match (online mirrors do).</summary>
        public int RoundSeed { get; private set; }
        public IReadOnlyList<SalvoCannonSetup> RoundSetups { get; private set; } = Array.Empty<SalvoCannonSetup>();
        public bool Over => Phase == SalvoSeriesPhase.Over;
        /// <summary>The winning team once Over, or -1 for a drawn series.</summary>
        public int WinnerTeam { get; private set; } = -1;
        public int RoundsToWin => Math.Max(1, _cfg.BestOf) / 2 + 1;
        /// <summary>True when no volley is in flight.</summary>
        public bool VolleyDone => !_volleyOpen;

        public SalvoSeries(SalvoConfig cfg, int seed, IList<SalvoPlayer> players)
        {
            _cfg = cfg ?? throw new ArgumentNullException(nameof(cfg));
            if (players == null || players.Count < cfg.MinCannons || players.Count > cfg.MaxCannons)
                throw new ArgumentException($"SALVO needs {cfg.MinCannons}-{cfg.MaxCannons} players.");
            bool anyTeam = false, anyFree = false;
            foreach (SalvoPlayer p in players) { if (p.Team < 0) anyFree = true; else anyTeam = true; }
            if (anyTeam && anyFree) throw new ArgumentException("Give every player a team, or none (free-for-all).");
            _rng = new SalvoRandom(seed);
            _players = new SalvoPlayer[players.Count];
            for (int i = 0; i < players.Count; i++)
            {
                SalvoPlayer p = players[i];
                p.Index = i;
                p.Money = cfg.StartingMoney;
                if (p.Team < 0) p.Team = -1;
                _players[i] = p;
            }
        }

        private int TeamOf(int player) => _players[player].Team < 0 ? player : _players[player].Team;

        // ------------------------------------------------------------ shop

        /// <summary>Buys one item for a player. Only while the shop is open. False if not for sale, unaffordable or full.</summary>
        public bool Buy(int player, SalvoItem item)
        {
            if (Phase != SalvoSeriesPhase.Shop || player < 0 || player >= _players.Length) return false;
            SalvoPlayer p = _players[player];
            int price = _cfg.Price(item);
            if (price <= 0 || p.Money < price) return false;
            if (item == SalvoItem.LightShield || item == SalvoItem.HeavyShield)
            {
                float pts = item == SalvoItem.LightShield ? _cfg.LightShield : _cfg.HeavyShield;
                if (p.PendingShield >= pts) return false;
                p.PendingShield = pts;
            }
            else
            {
                if (p.Items[(int)item] >= _cfg.MaxStack) return false;
                p.Items[(int)item]++;
            }
            p.Money -= price;
            Log(SalvoSeriesEventType.Bought, player, item, price);
            return true;
        }

        /// <summary>Lets every computer gunner that shops (ISalvoShopper) do its shopping.</summary>
        public void RunComputerShopping()
        {
            if (Phase != SalvoSeriesPhase.Shop) return;
            foreach (SalvoPlayer p in _players)
                if (p.Gunner is ISalvoShopper shopper)
                    Safely(p.Index, "OnShop", () => shopper.OnShop(new ShopView(this, p.Index)));
        }

        // ------------------------------------------------------------ rounds

        /// <summary>Closes the shop and starts the next round on a fresh map. Items, parachutes and shields move onto the cannons.</summary>
        public void StartRound()
        {
            if (Phase != SalvoSeriesPhase.Shop) throw new InvalidOperationException("The shop isn't open.");
            var setups = new SalvoCannonSetup[_players.Length];
            for (int i = 0; i < _players.Length; i++)
            {
                SalvoPlayer p = _players[i];
                var s = new SalvoCannonSetup { Name = p.Name, Team = p.Team, Shield = p.PendingShield, Parachutes = p.Items[(int)SalvoItem.Parachute] };
                for (int k = 1; k < SalvoItems.Count; k++) if (SalvoItems.IsOrderable((SalvoItem)k)) s.Items[k] = p.Items[k];
                Array.Clear(p.Items, 0, p.Items.Length);
                p.PendingShield = 0f;
                setups[i] = s;
            }
            int seed = (int)(_rng.NextULong() & 0x7FFFFFFF);
            RoundSeed = seed;
            RoundSetups = setups;
            Match = new SalvoMatch(_cfg, seed, setups);
            Phase = SalvoSeriesPhase.Playing;
            _shots = new List<SalvoShotReport>[_players.Length];
            for (int i = 0; i < _shots.Length; i++) _shots[i] = new List<SalvoShotReport>();
            Log(SalvoSeriesEventType.RoundStarted, amount: seed);

            foreach (SalvoPlayer p in _players)
            {
                if (p.Gunner == null) continue;
                var info = new SalvoRoundInfo(p.Index, Match.Cannons[p.Index].Team, Round, _cfg.MapWidth, _cfg.MapHeight, _cfg.TurnLimit, CannonViews());
                Safely(p.Index, "OnRoundStart", () => p.Gunner.OnRoundStart(info));
            }
        }

        /// <summary>
        /// Starts a volley: asks every standing computer gunner for its order, takes human orders from humanOrders
        /// (indexed by player; missing = skip), and launches everything together.
        /// </summary>
        public void BeginVolley(IList<SalvoOrder> humanOrders = null)
        {
            if (Phase != SalvoSeriesPhase.Playing) throw new InvalidOperationException("No round is being played.");
            if (_volleyOpen) throw new InvalidOperationException("A volley is already in flight.");
            _orders = new SalvoOrder[_players.Length];
            for (int i = 0; i < _players.Length; i++)
            {
                SalvoPlayer p = _players[i];
                if (!Match.Cannons[i].Alive) continue;
                if (p.Gunner == null) { _orders[i] = humanOrders != null && i < humanOrders.Count ? humanOrders[i] : SalvoOrder.Skip; continue; }
                var view = new GunnerView(this, i);
                SalvoOrder o = SalvoOrder.Skip;
                Safely(i, "OnVolley", () => o = p.Gunner.OnVolley(view));
                _orders[i] = o;
            }
            _volleyFirstEvent = Match.Events.Count;
            _volleyWind = Match.Wind;
            _volleyTurn = Match.Turn;
            _volleyOpen = true;
            Match.BeginVolley(_orders);
            if (Match.VolleyDone) AfterVolley();
        }

        /// <summary>Advances the volley in flight by one tick.</summary>
        public void Step()
        {
            if (!_volleyOpen) return;
            Match.Step();
            if (Match.VolleyDone) AfterVolley();
        }

        /// <summary>Plays one whole volley.</summary>
        public void PlayVolley(IList<SalvoOrder> humanOrders = null)
        {
            BeginVolley(humanOrders);
            while (_volleyOpen) Step();
        }

        /// <summary>Plays the whole series; human players (if any) skip every volley.</summary>
        public void RunToEnd()
        {
            while (!Over)
            {
                if (Phase == SalvoSeriesPhase.Shop) { RunComputerShopping(); StartRound(); }
                while (Phase == SalvoSeriesPhase.Playing) PlayVolley();
            }
        }

        /// <summary>The orders used in the last volley (what each cannon was told; skips for humans who sent nothing).</summary>
        public IReadOnlyList<SalvoOrder> LastOrders => _orders ?? Array.Empty<SalvoOrder>();

        /// <summary>A player's shots this round, oldest first.</summary>
        public IReadOnlyList<SalvoShotReport> ShotsOf(int player) => _shots != null ? _shots[player] : (IReadOnlyList<SalvoShotReport>)Array.Empty<SalvoShotReport>();

        private void AfterVolley()
        {
            _volleyOpen = false;
            IReadOnlyList<SalvoEvent> ev = Match.Events;
            for (int k = _volleyFirstEvent; k < ev.Count; k++)
            {
                SalvoEvent e = ev[k];
                if (e.Type == SalvoEventType.Smothered)
                    _shots[e.Cannon].Add(new SalvoShotReport(_volleyTurn, _orders[e.Cannon], _volleyWind, SalvoShotOutcome.Smothered, e.Position, -1));
                if (e.Type != SalvoEventType.Launched) continue;
                SalvoShotReport r = new SalvoShotReport(_volleyTurn, _orders[e.Cannon], _volleyWind, SalvoShotOutcome.TimedOut, e.Position, -1);
                for (int j = k + 1; j < ev.Count; j++)
                {
                    SalvoEvent f = ev[j];
                    if (f.Origin != e.Shell) continue;
                    if (f.Type == SalvoEventType.Blast) { r = new SalvoShotReport(_volleyTurn, _orders[e.Cannon], _volleyWind, SalvoShotOutcome.Landed, f.Position, f.Cannon); break; }
                    if (f.Type == SalvoEventType.OffMap)
                    {
                        r = new SalvoShotReport(_volleyTurn, _orders[e.Cannon], _volleyWind, f.Text == "timeout" ? SalvoShotOutcome.TimedOut : SalvoShotOutcome.OffMap, f.Position, -1);
                        break;
                    }
                }
                _shots[e.Cannon].Add(r);
            }
            var hurt = new HashSet<int>();
            for (int k = _volleyFirstEvent; k < ev.Count; k++)
            {
                SalvoEvent e = ev[k];
                if (e.Type == SalvoEventType.Launched || e.Type == SalvoEventType.Smothered) _players[e.Cannon].Shots++;
                else if (e.Type == SalvoEventType.Damage && e.Source >= 0 && TeamOf(e.Source) != TeamOf(e.Cannon)) hurt.Add(e.Source);
            }
            foreach (int i in hurt) _players[i].Hits++;
            if (Match.RoundOver) EndRound();
        }

        private void EndRound()
        {
            SalvoResult res = Match.Result;
            _results.Add(res);
            for (int i = 0; i < _players.Length; i++)
            {
                SalvoPlayer p = _players[i];
                SalvoCannon c = Match.Cannons[i];
                int dmg = (int)MathF.Round(c.DamageDealt * _cfg.MoneyPerDamage);
                int kills = c.Kills * _cfg.MoneyPerKill;
                int alive = c.Alive ? _cfg.MoneySurvival : 0;
                int total = dmg + kills + alive;
                p.Money += total;
                p.PaidDamage = dmg; p.PaidKills = kills; p.PaidSurvival = alive;
                p.Damage += c.DamageDealt; p.Kills += c.Kills;
                Log(SalvoSeriesEventType.Earned, i, amount: total, text: $"damage ${dmg}, kills ${kills}, survival ${alive}");
                for (int k = 1; k < SalvoItems.Count; k++) if (SalvoItems.IsOrderable((SalvoItem)k)) p.Items[k] = c.Count((SalvoItem)k);
                p.Items[(int)SalvoItem.Parachute] = c.Parachutes;
            }
            if (res.Draw) Log(SalvoSeriesEventType.RoundDrawn);
            else
            {
                foreach (SalvoPlayer p in _players) if (TeamOf(p.Index) == res.WinnerTeam) p.Wins++;
                Log(SalvoSeriesEventType.RoundWon, amount: res.WinnerTeam);
            }

            int bestWins = 0;
            foreach (SalvoPlayer p in _players) bestWins = Math.Max(bestWins, p.Wins);
            if (bestWins >= RoundsToWin || Round >= Math.Max(1, _cfg.BestOf))
            {
                var leaders = new List<int>();
                foreach (SalvoPlayer p in _players)
                    if (p.Wins == bestWins && bestWins > 0 && !leaders.Contains(TeamOf(p.Index))) leaders.Add(TeamOf(p.Index));
                WinnerTeam = leaders.Count == 1 ? leaders[0] : -1;
                Phase = SalvoSeriesPhase.Over;
                Log(SalvoSeriesEventType.SeriesOver, amount: WinnerTeam, text: WinnerTeam >= 0 ? $"team {WinnerTeam} wins the series" : "series drawn");
                return;
            }
            Round++;
            Phase = SalvoSeriesPhase.Shop;
        }

        // ------------------------------------------------------------ gunner plumbing

        private void Safely(int player, string call, Action a)
        {
            try { a(); }
            catch (Exception ex)
            {
                string what = ex is SalvoBudgetExceededException ? "ran out of operation budget (" + ex.Message + ")" : ex.GetType().Name + ": " + ex.Message;
                Log(SalvoSeriesEventType.GunnerError, player, text: $"{call}: {what}");
            }
        }

        private void Log(SalvoSeriesEventType type, int player = -1, SalvoItem item = SalvoItem.Basic, int amount = 0, string text = null) =>
            _events.Add(new SalvoSeriesEvent { Round = Round, Type = type, Player = player, Item = item, Amount = amount, Text = text });

        private SalvoCannonView[] CannonViews()
        {
            var a = new SalvoCannonView[Match.Cannons.Count];
            for (int i = 0; i < a.Length; i++)
            {
                SalvoCannon c = Match.Cannons[i];
                a[i] = new SalvoCannonView(c.Index, c.Team, c.X, c.Y, c.Health, c.MaxHealth, c.Shield, c.Alive, c.Buried);
            }
            return a;
        }

        /// <summary>A fingerprint of the series: every player's money, wins and items, plus the current match.</summary>
        public ulong StateHash()
        {
            ulong h = Match != null ? Match.StateHash() : 1469598103934665603UL;
            void Mix(ulong v) { h ^= v; h *= 1099511628211UL; }
            foreach (SalvoPlayer p in _players)
            {
                Mix((ulong)p.Money); Mix((ulong)p.Wins); Mix((ulong)BitConverter.SingleToInt32Bits(p.PendingShield));
                foreach (int n in p.Items) Mix((ulong)n);
            }
            Mix((ulong)Round); Mix((ulong)Phase); Mix((ulong)(WinnerTeam + 1)); Mix(_rng.State); Mix((ulong)_events.Count);
            return h;
        }

        private sealed class GunnerView : ISalvoView
        {
            private readonly SalvoTerrain _terrain;

            public GunnerView(SalvoSeries s, int me)
            {
                SalvoMatch m = s.Match;
                SalvoCannon c = m.Cannons[me];
                Turn = m.Turn; Round = s.Round; Wind = m.Wind; MapWidth = m.Terrain.Width; MapHeight = s._cfg.MapHeight; TurnLimit = s._cfg.TurnLimit;
                Cannons = s.CannonViews();
                Me = Cannons[me];
                float[] h = m.Terrain.ToArray();
                Terrain = h;
                _terrain = new SalvoTerrain(h);
                _counts = new int[SalvoItems.Count];
                for (int k = 0; k < _counts.Length; k++) _counts[k] = c.Count((SalvoItem)k);
                Parachutes = c.Parachutes;
                MyShots = s._shots[me].ToArray();
                LastHitBy = -1;
                for (int k = m.Events.Count - 1; k >= 0 && LastHitBy < 0; k--)
                {
                    SalvoEvent e = m.Events[k];
                    if (e.Type == SalvoEventType.Damage && e.Cannon == me && e.Source >= 0 && m.Cannons[e.Source].Team != c.Team) LastHitBy = e.Source;
                }
            }

            private readonly int[] _counts;
            public int Turn { get; }
            public int Round { get; }
            public float Wind { get; }
            public float MapWidth { get; }
            public float MapHeight { get; }
            public int TurnLimit { get; }
            public SalvoCannonView Me { get; }
            public IReadOnlyList<SalvoCannonView> Cannons { get; }
            public IReadOnlyList<float> Terrain { get; }
            public float HeightAt(float x) => _terrain.HeightAt(x);
            public int Count(SalvoItem item) => (int)item >= 0 && (int)item < _counts.Length ? _counts[(int)item] : 0;
            public int Parachutes { get; }
            public IReadOnlyList<SalvoShotReport> MyShots { get; }
            public int LastHitBy { get; }
        }

        private sealed class ShopView : ISalvoShop
        {
            private readonly SalvoSeries _s;
            public ShopView(SalvoSeries s, int me) { _s = s; Me = me; }
            public int Me { get; }
            public int Round => _s.Round;
            public int Money => _s._players[Me].Money;
            public int Price(SalvoItem item) => _s._cfg.Price(item);
            public float Shield => _s._players[Me].PendingShield;
            public int Count(SalvoItem item)
            {
                SalvoPlayer p = _s._players[Me];
                if (item == SalvoItem.LightShield) return p.PendingShield >= _s._cfg.LightShield ? 1 : 0;
                if (item == SalvoItem.HeavyShield) return p.PendingShield >= _s._cfg.HeavyShield ? 1 : 0;
                return (int)item >= 0 && (int)item < SalvoItems.Count ? p.Count(item) : 0;
            }
            public bool Buy(SalvoItem item) => _s.Buy(Me, item);
        }
    }
}
