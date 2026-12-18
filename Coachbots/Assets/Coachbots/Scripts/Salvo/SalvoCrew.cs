using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Coachbots.Api;

namespace Coachbots.Salvo
{
    // ==================================================================================================================
    // The AI gunner crew (step 3). A human player speaks or types an order; their gunner (a Claude call with a
    // personality) turns the words into a new angle and power and radios back. The weapon comes from the picker, not
    // the words. Orders sent before the shot clock ends count; the volley waits a short grace for translations still
    // coming back, then fires. Silence, a translation that's still not back, or one that failed: no shot.
    // Once every standing player has an order in, the volley fires without waiting out the clock (designer 2026-12-18).
    // ==================================================================================================================

    /// <summary>The gunner personalities (doc: the starting roster).</summary>
    public enum SalvoGunnerPersonality
    {
        /// <summary>Brags, rounds orders up ("a bit more" becomes a lot more).</summary>
        CockyAce,
        /// <summary>Panics after near misses, takes orders very literally, apologizes constantly.</summary>
        NervousRookie,
        /// <summary>Dry and terse; quietly corrects obviously bad orders a little.</summary>
        OldVeteran,
        /// <summary>Wants precise numbers; vague orders get small, cautious changes.</summary>
        ByTheBook,
    }

    public static class SalvoGunners
    {
        public static readonly SalvoGunnerPersonality[] All =
            { SalvoGunnerPersonality.CockyAce, SalvoGunnerPersonality.NervousRookie, SalvoGunnerPersonality.OldVeteran, SalvoGunnerPersonality.ByTheBook };

        /// <summary>The name shown in the gunner picker.</summary>
        public static string Title(SalvoGunnerPersonality p)
        {
            switch (p)
            {
                case SalvoGunnerPersonality.CockyAce: return "Cocky ace";
                case SalvoGunnerPersonality.NervousRookie: return "Nervous rookie";
                case SalvoGunnerPersonality.OldVeteran: return "Old veteran";
                default: return "By-the-book officer";
            }
        }

        /// <summary>One line for the picker (the design doc's description).</summary>
        public static string Blurb(SalvoGunnerPersonality p)
        {
            switch (p)
            {
                case SalvoGunnerPersonality.CockyAce: return "Brags, rounds orders up. Great when you're bold.";
                case SalvoGunnerPersonality.NervousRookie: return "Takes orders very literally, panics after near misses, apologizes constantly.";
                case SalvoGunnerPersonality.OldVeteran: return "Dry and terse. Quietly corrects obviously bad orders a little.";
                default: return "Wants precise numbers. Vague orders get small, cautious changes.";
            }
        }

        /// <summary>The prompt's key for a personality.</summary>
        public static string Key(SalvoGunnerPersonality p)
        {
            switch (p)
            {
                case SalvoGunnerPersonality.CockyAce: return "cocky_ace";
                case SalvoGunnerPersonality.NervousRookie: return "nervous_rookie";
                case SalvoGunnerPersonality.OldVeteran: return "old_veteran";
                default: return "by_the_book";
            }
        }
    }

    /// <summary>Where a cannon's barrel points. Kept between volleys; the gunner changes it.</summary>
    public struct SalvoAim
    {
        public float Angle;
        public float Power;
        public SalvoAim(float angle, float power) { Angle = angle; Power = power; }
        public override string ToString() => $"{Angle:0.#}deg {Power:0.#}%";
    }

    /// <summary>Another cannon, as the gunner hears about it.</summary>
    public readonly struct SalvoRadioContact
    {
        public readonly string Name;
        public readonly float X, Y, Health;
        public readonly bool Alive, Ally;
        public SalvoRadioContact(string name, float x, float y, float health, bool alive, bool ally) { Name = name; X = x; Y = y; Health = health; Alive = alive; Ally = ally; }
    }

    /// <summary>Everything a translation needs: the words, the gunner, the aim, the last shot and the wind.</summary>
    public sealed class SalvoTranslationRequest
    {
        /// <summary>The player (cannon index) the words came from.</summary>
        public int Player = -1;
        public SalvoGunnerPersonality Personality;
        public string Words = "";
        public string CannonName = "";
        public SalvoAim Aim;
        /// <summary>The weapon the player picked (for the gunner's reply only; the words don't change it).</summary>
        public SalvoItem Item;
        public float Wind;
        public float MyX, MyY;
        public float MapWidth = 2400f;
        public int Turn;
        public bool HasLastShot;
        public SalvoShotReport LastShot;
        public IReadOnlyList<SalvoRadioContact> Others = Array.Empty<SalvoRadioContact>();
        public string Model = "claude-sonnet-5-5";
        public string Effort = "low";
    }

    /// <summary>A gunner's answer: the new aim and what it radios back.</summary>
    public sealed class SalvoTranslation
    {
        public bool Ok;
        public SalvoAim Aim;
        public string Reply = "";
        public string Error;
        public long Milliseconds;
        public long InputTokens, OutputTokens, CacheReadTokens, CacheWriteTokens;
        public string Model;

        public static SalvoTranslation Failed(string error) => new SalvoTranslation { Ok = false, Error = error };
    }

    /// <summary>Turns words into an aim. The real one calls Claude (Coachbots.Coach.SalvoGunnerTranslator); tests use the fake.</summary>
    public interface ISalvoTranslator
    {
        Task<SalvoTranslation> TranslateAsync(SalvoTranslationRequest req, CancellationToken ct = default);
    }

    /// <summary>What happened to a player's shot when the volley closed.</summary>
    public enum SalvoDeskOutcome
    {
        /// <summary>The order was translated in time: the cannon fires.</summary>
        Fired,
        /// <summary>No order before the clock ran out.</summary>
        Silent,
        /// <summary>The translation wasn't back by the end of the grace period.</summary>
        Late,
        /// <summary>The translation came back with an error.</summary>
        Failed,
    }

    public sealed class SalvoDeskResult
    {
        public SalvoDeskOutcome Outcome;
        /// <summary>The order to fire (Skip unless Fired).</summary>
        public SalvoOrder Order;
        /// <summary>The translation (null if silent or late, or for an item used without a word).</summary>
        public SalvoTranslation Translation;
    }

    /// <summary>
    /// Collects one volley's human orders against the shot clock. Time is passed in (seconds, any origin) so it runs
    /// the same on a server, in a viewer or in a check. Thread-safe: translations may complete on other threads.
    /// The latest order a player sends before the clock ends is the one that counts; while it's still out, or if it comes
    /// to nothing, the last one answered this volley stands. A repair kit, digout or dirt wall picked is an order by itself.
    /// </summary>
    public sealed class SalvoOrderDesk
    {
        private readonly object _lock = new object();
        private readonly int[] _ticket;
        private readonly SalvoTranslation[] _done;
        private readonly SalvoTranslation[] _good;
        private readonly SalvoItem[] _item;
        private readonly bool[] _hold;
        private int _nextTicket = 1;

        public float ClockSeconds { get; }
        public float GraceSeconds { get; }
        public bool IsOpen { get; private set; }
        public float OpenedAt { get; private set; }
        public float ClockEndsAt => OpenedAt + ClockSeconds;
        public float GraceEndsAt => ClockEndsAt + GraceSeconds;
        /// <summary>Someone still talking or typing when the clock runs out gets this long to get their words in.</summary>
        public const float HoldSeconds = 1.5f;
        /// <summary>Goes up with every order, answer, pick and hold: a host can tell when the desk has gone quiet.</summary>
        public int Changes { get; private set; }

        public SalvoOrderDesk(int players, float clockSeconds, float graceSeconds)
        {
            _ticket = new int[players]; _done = new SalvoTranslation[players]; _good = new SalvoTranslation[players]; _item = new SalvoItem[players]; _hold = new bool[players];
            ClockSeconds = clockSeconds; GraceSeconds = graceSeconds;
        }

        /// <summary>Starts a volley's clock. Items carry over from the last volley unless picked again.</summary>
        public void Open(float now)
        {
            lock (_lock)
            {
                Array.Clear(_ticket, 0, _ticket.Length);
                Array.Clear(_done, 0, _done.Length);
                Array.Clear(_good, 0, _good.Length);
                Changes++;
                OpenedAt = now;
                IsOpen = true;
            }
        }

        /// <summary>Records that a player sent an order. Returns its ticket for <see cref="Complete"/>, or 0 if the clock has run out.</summary>
        public int Submit(int player, float now)
        {
            lock (_lock)
            {
                if (!CanSubmit(player, now)) return 0;
                _ticket[player] = _nextTicket++;
                _done[player] = null;
                Changes++;
                return _ticket[player];
            }
        }

        /// <summary>The clock is still running for this player (a little longer if they were mid-sentence at the buzzer).</summary>
        public bool CanSubmit(int player, float now)
        {
            lock (_lock) return IsOpen && player >= 0 && player < _ticket.Length && now <= ClockEndsAt + (_hold[player] ? HoldSeconds : 0f);
        }

        /// <summary>The player is typing or talking: the volley won't fire early under them.</summary>
        public void Hold(int player, bool on)
        {
            lock (_lock)
            {
                if (player < 0 || player >= _hold.Length || _hold[player] == on) return;
                _hold[player] = on;
                Changes++;
            }
        }

        /// <summary>The weapon picker: what the player's next shot uses. Allowed until the volley closes.</summary>
        public void PickItem(int player, SalvoItem item)
        {
            lock (_lock)
            {
                if (player < 0 || player >= _item.Length || _item[player] == item) return;
                _item[player] = item;
                Changes++;
            }
        }

        private static bool IsAction(SalvoItem item) => SalvoItems.IsOrderable(item) && !SalvoItems.IsShot(item);

        public SalvoItem ItemOf(int player) { lock (_lock) return _item[player]; }

        /// <summary>A translation came back. Ignored (false) if a newer order replaced it or the volley already closed.</summary>
        public bool Complete(int ticket, SalvoTranslation t)
        {
            lock (_lock)
            {
                if (!IsOpen || ticket <= 0) return false;
                int p = Array.IndexOf(_ticket, ticket);
                if (p < 0) return false;
                _done[p] = t ?? SalvoTranslation.Failed("no answer");
                if (_done[p].Ok) _good[p] = _done[p];
                Changes++;
                return true;
            }
        }

        /// <summary>True when an order is waiting for its translation.</summary>
        public bool Pending(int player) { lock (_lock) return _ticket[player] > 0 && _done[player] == null; }

        /// <summary>The last order answered this volley (what would fire now), or null.</summary>
        public SalvoTranslation GoodOf(int player) { lock (_lock) return _good[player]; }

        /// <summary>This player needs nothing more: their latest order is answered, or they picked an item that needs no words.</summary>
        public bool IsIn(int player)
        {
            lock (_lock)
            {
                if (_hold[player]) return false;
                if (_ticket[player] > 0) return _done[player] != null && _done[player].Ok;
                return IsAction(_item[player]);
            }
        }

        /// <summary>The player has given an order this volley (words, or an item that needs none).</summary>
        public bool HasOrder(int player) { lock (_lock) return IsOpen && (_ticket[player] > 0 || IsAction(_item[player])); }

        /// <summary>True once the clock has run out and every translation is back, or the grace period is over too.</summary>
        public bool ReadyToFire(float now)
        {
            lock (_lock)
            {
                if (!IsOpen || now < ClockEndsAt) return false;
                if (now >= GraceEndsAt) return true;
                for (int i = 0; i < _ticket.Length; i++)
                {
                    if (_ticket[i] > 0 && _done[i] == null) return false;
                    if (_hold[i] && now < ClockEndsAt + HoldSeconds) return false;
                }
                return true;
            }
        }

        /// <summary>Closes the volley: one result per player.</summary>
        public SalvoDeskResult[] Close()
        {
            lock (_lock)
            {
                IsOpen = false;
                var r = new SalvoDeskResult[_ticket.Length];
                for (int i = 0; i < r.Length; i++)
                {
                    var x = new SalvoDeskResult { Order = SalvoOrder.Skip, Translation = _good[i] ?? _done[i] };
                    if (_good[i] != null)
                    {
                        x.Outcome = SalvoDeskOutcome.Fired;
                        x.Order = SalvoOrder.Shot(_good[i].Aim.Angle, _good[i].Aim.Power, _item[i]);
                    }
                    else if (IsAction(_item[i])) { x.Outcome = SalvoDeskOutcome.Fired; x.Order = SalvoOrder.Use(_item[i]); }
                    else if (_ticket[i] == 0) x.Outcome = SalvoDeskOutcome.Silent;
                    else if (_done[i] == null) x.Outcome = SalvoDeskOutcome.Late;
                    else x.Outcome = SalvoDeskOutcome.Failed;
                    r[i] = x;
                }
                return r;
            }
        }
    }

    /// <summary>One human player's gunner: personality, aim and the last thing it said.</summary>
    public sealed class SalvoCrewMember
    {
        public int Player { get; internal set; }
        public SalvoGunnerPersonality Personality { get; internal set; }
        public SalvoAim Aim { get; internal set; }
        public string LastReply { get; internal set; } = "";
        /// <summary>Everything the player has said this volley, in order (orders given in one volley add up).</summary>
        public string Said { get; internal set; } = "";
        /// <summary>Words sent whose answer isn't back yet: a newer order goes to the gunner together with them.</summary>
        internal string Waiting = "";
        public SalvoDeskOutcome LastOutcome { get; internal set; } = SalvoDeskOutcome.Silent;
    }

    /// <summary>
    /// The crew for a series: one gunner per human player, the order desk, and the translator. A host calls
    /// <see cref="OpenVolley"/>, forwards each player's words to <see cref="SayAsync"/> and their weapon picks to
    /// <see cref="PickItem"/>, waits until <see cref="ReadyToFire"/>, then <see cref="CloseVolley"/> and passes the
    /// orders to <see cref="SalvoSeries.BeginVolley"/>. Time comes from the clock function given (seconds).
    /// </summary>
    public sealed class SalvoCrew
    {
        private readonly SalvoSeries _series;
        private readonly ISalvoTranslator _translator;
        private readonly Func<float> _clock;
        private readonly SalvoCrewMember[] _members;
        private int _round = -1;

        public SalvoOrderDesk Desk { get; }
        /// <summary>One per player; null for computer players.</summary>
        public IReadOnlyList<SalvoCrewMember> Members => _members;
        /// <summary>The results of the last closed volley, one per player (null before the first).</summary>
        public IReadOnlyList<SalvoDeskResult> LastResults { get; private set; }
        /// <summary>Every translation that came back, for cost accounting (and late ones too).</summary>
        public event Action<int, SalvoTranslation> Translated;
        /// <summary>An answer that counts (player, the words it answers, the answer): not one a newer order replaced, nor one that came too late.</summary>
        public event Action<int, string, SalvoTranslation> Answered;

        // Firing early: the desk has been quiet, with everyone's order in, since this moment.
        private int _seenChanges = -1;
        private float _quietSince;

        public SalvoCrew(SalvoSeries series, ISalvoTranslator translator, Func<float> clock)
        {
            _series = series ?? throw new ArgumentNullException(nameof(series));
            _translator = translator ?? throw new ArgumentNullException(nameof(translator));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _members = new SalvoCrewMember[series.Players.Count];
            for (int i = 0; i < _members.Length; i++)
            {
                SalvoPlayer p = series.Players[i];
                if (!p.IsComputer) _members[i] = new SalvoCrewMember { Player = i, Personality = p.Personality };
            }
            Desk = new SalvoOrderDesk(_members.Length, series.Config.ShotClockSeconds, series.Config.TranslationGraceSeconds);
        }

        /// <summary>The aim every gunner starts a round with: 45 degrees toward the nearest enemy, 50% power.</summary>
        public static SalvoAim StartingAim(SalvoMatch m, int me)
        {
            SalvoCannon c = m.Cannons[me];
            float best = float.MaxValue, dir = 1f;
            foreach (SalvoCannon o in m.Cannons)
                if (o.Alive && o.Team != c.Team && MathF.Abs(o.X - c.X) < best) { best = MathF.Abs(o.X - c.X); dir = o.X >= c.X ? 1f : -1f; }
            return new SalvoAim(dir > 0 ? 45f : 135f, 50f);
        }

        /// <summary>Starts the shot clock for the next volley (resetting aims and weapons at the start of a round).</summary>
        public void OpenVolley()
        {
            if (_series.Phase != SalvoSeriesPhase.Playing) throw new InvalidOperationException("No round is being played.");
            if (_series.Round != _round)
            {
                _round = _series.Round;
                foreach (SalvoCrewMember m in _members)
                {
                    if (m == null) continue;
                    m.Aim = StartingAim(_series.Match, m.Player);
                    m.LastReply = "";
                    Desk.PickItem(m.Player, SalvoItem.Basic);
                }
            }
            foreach (SalvoCrewMember m in _members)
            {
                if (m == null) continue;
                m.Said = ""; m.Waiting = "";
                // Back to the basic shell when the weapon has run out, and after an item: those are picked each time.
                SalvoItem item = Desk.ItemOf(m.Player);
                if (_series.Match.Cannons[m.Player].Count(item) <= 0 || !SalvoItems.IsShot(item)) Desk.PickItem(m.Player, SalvoItem.Basic);
            }
            _seenChanges = -1;
            Desk.Open(_clock());
        }

        public void PickItem(int player, SalvoItem item) => Desk.PickItem(player, item);

        /// <summary>Where a player's barrel points right now: what their gunner last set this volley, else the aim carried over.</summary>
        public SalvoAim AimOf(int player)
        {
            SalvoTranslation t = Desk.IsOpen ? Desk.GoodOf(player) : null;
            return t != null ? t.Aim : _members[player].Aim;
        }

        /// <summary>
        /// A player's order. Returns false at once if the clock has run out (the words are dropped); otherwise sends
        /// them to the translator and completes when it answers (the answer counts only if it's in time).
        /// </summary>
        public async Task<bool> SayAsync(int player, string words, CancellationToken ct = default)
        {
            if (player < 0 || player >= _members.Length || _members[player] == null || string.IsNullOrWhiteSpace(words)) return false;
            if (!_series.Match.Cannons[player].Alive) return false;
            int ticket = Desk.Submit(player, _clock());
            if (ticket == 0) return false;
            SalvoCrewMember me = _members[player];
            words = words.Trim();
            me.Said = Join(me.Said, words);
            // An order still out is replaced by this one, so its words go along: nothing said this volley is lost.
            lock (me) me.Waiting = words = Join(me.Waiting, words);
            SalvoTranslationRequest req = BuildRequest(player, words);
            SalvoTranslation t;
            try { t = await _translator.TranslateAsync(req, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { t = SalvoTranslation.Failed("cancelled"); }
            catch (Exception e) { t = SalvoTranslation.Failed(e.Message); }
            if (t == null) t = SalvoTranslation.Failed("no answer");
            if (t.Ok) t.Aim = new SalvoAim(Clamp(t.Aim.Angle, 0f, 180f), Clamp(t.Aim.Power, 0f, 100f));
            Translated?.Invoke(player, t);
            if (Desk.Complete(ticket, t))
            {
                lock (me) if (me.Waiting == words) me.Waiting = "";
                Answered?.Invoke(player, words, t);
            }
            return true;
        }

        private const int MaxSaid = 400;
        private static string Join(string before, string more)
        {
            string s = string.IsNullOrEmpty(before) ? more : before.TrimEnd('.', '!', '?', ' ') + ". " + more;
            return s.Length <= MaxSaid ? s : s.Substring(s.Length - MaxSaid);
        }

        /// <summary>
        /// Every standing player's order is in (a player <paramref name="away"/> says isn't here doesn't count). The volley
        /// then fires once the desk has been quiet for SalvoConfig.OrdersInSeconds: time to say one more thing.
        /// </summary>
        public bool AllIn(Func<int, bool> away = null)
        {
            if (!Desk.IsOpen) return false;
            bool any = false;
            foreach (SalvoCrewMember m in _members)
            {
                if (m == null || !_series.Match.Cannons[m.Player].Alive || (away != null && away(m.Player))) continue;
                if (!Desk.IsIn(m.Player)) return false;
                any = true;
            }
            return any;
        }

        /// <summary>
        /// Time to fire: the clock has run out (and the answers are back or the grace is over), or everyone's order has been
        /// in for a moment. Hosts ask this every frame or poll.
        /// </summary>
        public bool ReadyToFire(Func<int, bool> away = null)
        {
            float now = _clock();
            if (Desk.ReadyToFire(now)) return true;
            if (!AllIn(away)) { _seenChanges = -1; return false; }
            if (Desk.Changes != _seenChanges) { _seenChanges = Desk.Changes; _quietSince = now; }
            return now - _quietSince >= _series.Config.OrdersInSeconds;
        }

        /// <summary>Closes the volley and returns the orders for SalvoSeries.BeginVolley (computer players' slots are left as Skip).</summary>
        public SalvoOrder[] CloseVolley()
        {
            SalvoDeskResult[] results = Desk.Close();
            var orders = new SalvoOrder[results.Length];
            for (int i = 0; i < results.Length; i++)
            {
                SalvoCrewMember m = _members[i];
                if (m == null) { results[i] = null; continue; }
                SalvoDeskResult r = results[i];
                m.LastOutcome = r.Outcome;
                if (r.Translation != null && r.Translation.Ok) m.LastReply = r.Translation.Reply ?? "";
                if (r.Outcome != SalvoDeskOutcome.Fired) continue;
                if (r.Translation != null && r.Translation.Ok) m.Aim = r.Translation.Aim;
                SalvoOrder o = r.Order;
                if (!SalvoItems.IsShot(o.Item))
                {
                    // The item's used where the cannon stands; a dirt wall goes up on the side the barrel points to.
                    o.Angle = m.Aim.Angle; o.Power = m.Aim.Power;
                    if (_series.Match.Cannons[i].Count(o.Item) <= 0) { r.Outcome = m.LastOutcome = SalvoDeskOutcome.Silent; r.Order = SalvoOrder.Skip; continue; }
                }
                // A picked weapon that has run out falls back to the basic shell.
                if (_series.Match.Cannons[i].Count(o.Item) <= 0) { o.Item = SalvoItem.Basic; Desk.PickItem(i, SalvoItem.Basic); }
                orders[i] = o;
            }
            LastResults = results;
            return orders;
        }

        /// <summary>The request for a player's words right now. Public so hosts and checks can see what the gunner is told.</summary>
        public SalvoTranslationRequest BuildRequest(int player, string words)
        {
            SalvoMatch m = _series.Match;
            SalvoCannon me = m.Cannons[player];
            IReadOnlyList<SalvoShotReport> shots = _series.ShotsOf(player);
            var others = new List<SalvoRadioContact>();
            foreach (SalvoCannon c in m.Cannons)
                if (c.Index != player) others.Add(new SalvoRadioContact(c.Name, c.X, c.Y, c.Health, c.Alive, c.Team == me.Team));
            return new SalvoTranslationRequest
            {
                Player = player, Personality = _members[player].Personality, Words = words.Trim(), CannonName = me.Name, Aim = AimOf(player),
                Item = Desk.ItemOf(player), Wind = m.Wind, MyX = me.X, MyY = me.Y, MapWidth = m.Terrain.Width, Turn = m.Turn,
                HasLastShot = shots.Count > 0, LastShot = shots.Count > 0 ? shots[shots.Count - 1] : default, Others = others,
            };
        }

        private static float Clamp(float v, float lo, float hi) => float.IsNaN(v) ? lo : v < lo ? lo : v > hi ? hi : v;
    }

    /// <summary>
    /// A stand-in translator that reads keywords instead of calling Claude, for checks and offline play. It follows the
    /// doc's order sizes ("a bit" 2 deg / 3%, plain 5 deg / 8%, "a lot" 12 deg / 20%), scaled by personality (cocky x1.5,
    /// by-the-book x0.5 for vague orders). Exact numbers ("power 70", "60 degrees") are taken as given. "higher" /
    /// "lower" steepen or flatten the arc, "left" / "right" swing the barrel. "fail" fails; DelayMs delays every answer.
    /// </summary>
    public sealed class FakeSalvoTranslator : ISalvoTranslator
    {
        public int DelayMs;
        public const long FakeInputTokens = 900, FakeOutputTokens = 60;

        public async Task<SalvoTranslation> TranslateAsync(SalvoTranslationRequest req, CancellationToken ct = default)
        {
            if (DelayMs > 0) await Task.Delay(DelayMs, ct).ConfigureAwait(false);
            return Translate(req);
        }

        public static SalvoTranslation Translate(SalvoTranslationRequest req)
        {
            string w = " " + (req.Words ?? "").ToLowerInvariant() + " ";
            if (w.Contains("fail")) return new SalvoTranslation { Ok = false, Error = "fake translator failed on purpose", InputTokens = FakeInputTokens, OutputTokens = FakeOutputTokens };
            bool big = w.Contains("a lot") || w.Contains(" way ") || w.Contains("much");
            bool small = w.Contains("a bit") || w.Contains("a little") || w.Contains("slightly") || w.Contains("tad");
            float deg = big ? 12f : small ? 2f : 5f, pct = big ? 20f : small ? 3f : 8f;
            float scale = req.Personality == SalvoGunnerPersonality.CockyAce ? 1.5f : req.Personality == SalvoGunnerPersonality.ByTheBook ? 0.5f : 1f;
            deg *= scale; pct *= scale;

            float angle = req.Aim.Angle, power = req.Aim.Power;
            float? exactPower = Number(w, "power "), exactAngle = Number(w, "angle ");
            exactPower ??= NumberBefore(w, " percent") ?? NumberBefore(w, "%");
            exactAngle ??= NumberBefore(w, " degrees");
            if (exactPower.HasValue) power = exactPower.Value;
            else if (w.Contains("more power") || w.Contains("harder") || w.Contains("further") || w.Contains("longer")) power += pct;
            else if (w.Contains("less power") || w.Contains("softer") || w.Contains("shorter")) power -= pct;
            if (exactAngle.HasValue) angle = exactAngle.Value;
            else
            {
                float towardUp = angle < 90f ? 1f : -1f;
                if (w.Contains("higher") || w.Contains("steeper") || w.Contains("lob")) angle += towardUp * deg;
                else if (w.Contains("lower") || w.Contains("flatter")) angle -= towardUp * deg;
                if (w.Contains(" left")) angle += deg;
                else if (w.Contains(" right")) angle -= deg;
            }
            angle = angle < 0f ? 0f : angle > 180f ? 180f : angle;
            power = power < 0f ? 0f : power > 100f ? 100f : power;
            return new SalvoTranslation
            {
                Ok = true, Aim = new SalvoAim(angle, power), Reply = $"Copy, {angle:0} degrees, {power:0} percent.",
                InputTokens = FakeInputTokens, OutputTokens = FakeOutputTokens, Model = "fake",
            };
        }

        private static float? Number(string w, string key)
        {
            int i = w.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return null;
            int s = i + key.Length, e = s;
            while (e < w.Length && (char.IsDigit(w[e]) || w[e] == '.')) e++;
            return e > s && float.TryParse(w.Substring(s, e - s), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : (float?)null;
        }

        private static float? NumberBefore(string w, string key)
        {
            int i = w.IndexOf(key, StringComparison.Ordinal);
            if (i <= 0) return null;
            int e = i, s = e;
            while (s > 0 && (char.IsDigit(w[s - 1]) || w[s - 1] == '.')) s--;
            return e > s && float.TryParse(w.Substring(s, e - s), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : (float?)null;
        }
    }
}
