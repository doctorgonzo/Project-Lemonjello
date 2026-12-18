using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Salvo;
using Coachbots.Salvo.Samples;

namespace Coachbots.SalvoViewer
{
    /// <summary>
    /// SALVO against computer gunners on this machine: one player (cannon 0) and sample gunners in the other seats.
    /// Runs the series and crew itself, with the same shot clock and grace, and hands the screens the same round,
    /// volley and state messages a server would.
    /// </summary>
    public sealed class SalvoLocalGame : SalvoGame
    {
        /// <summary>Pause after a volley lands before the next clock (as online).</summary>
        public const float AfterVolleySeconds = 1.5f;

        private readonly SalvoSeries _series;
        private readonly SalvoCrew _crew;
        private readonly string[] _gunners;
        private readonly Func<float> _clock;
        private SalvoRoomPhase _phase = SalvoRoomPhase.Shop;
        private bool _ready;
        private float _flyUntil;
        private bool _skip;

        public override bool Online => false;

        /// <param name="cannons">2 to 6.</param>
        /// <param name="teams">Two sides on alternating seats (4 or 6 cannons).</param>
        public SalvoLocalGame(string playerName, SalvoGunnerPersonality gunner, int cannons, int bestOf, bool teams, ISalvoTranslator translator, Func<float> clock, int seed, SalvoSkill skill = SalvoSkill.Normal)
        {
            _clock = clock;
            var rng = new Random(seed);
            var players = new SalvoPlayer[cannons];
            _gunners = new string[cannons];
            (string Sample, string Title)[] dealt = SalvoSampleGunners.Deal(cannons - 1, rng);
            for (int i = 0; i < cannons; i++)
            {
                int team = teams ? i % 2 : -1;
                if (i == 0)
                {
                    players[i] = new SalvoPlayer { Name = playerName, Team = team, Personality = gunner };
                    _gunners[i] = SalvoGunners.Key(gunner);
                }
                else
                {
                    (string sample, string title) = dealt[i - 1];
                    players[i] = new SalvoPlayer { Name = title, Team = team, Gunner = SalvoSampleGunners.Make(sample, skill) };
                    _gunners[i] = sample;
                }
            }
            _series = new SalvoSeries(new SalvoConfig { BestOf = bestOf }, rng.Next(), players);
            _crew = new SalvoCrew(_series, translator, clock);
            _crew.Answered += Answered;
            _series.RunComputerShopping();
            Rebuild();
        }

        public SalvoSeries Series => _series;

        public override void Update(float now)
        {
            while (_answers.TryDequeue(out SalvoRadioInfo r)) OnRadio(r);
            switch (_phase)
            {
                case SalvoRoomPhase.Shop:
                    if (_ready) StartRound(now);
                    break;
                case SalvoRoomPhase.Clock:
                    // Out of the round: no clock, the computers fire on.
                    if (!_series.Match.Cannons[0].Alive || _crew.ReadyToFire()) Fire(now);
                    break;
                case SalvoRoomPhase.Flying:
                    if (_skip)
                    {
                        // Straight to the round's last volley, which then plays out on screen.
                        while (_series.Phase == SalvoSeriesPhase.Playing) { OpenVolley(); Fire(now); }
                        _skip = false;
                    }
                    if (now < _flyUntil) break;
                    if (_series.Phase == SalvoSeriesPhase.Playing) OpenVolley();
                    else if (_series.Phase == SalvoSeriesPhase.Shop) { _series.RunComputerShopping(); _ready = false; _phase = SalvoRoomPhase.Shop; }
                    else _phase = SalvoRoomPhase.Over;
                    break;
            }
            Rebuild();
        }

        private void StartRound(float now)
        {
            _ready = false;
            _series.StartRound();
            OnRound(new SalvoRoundStartInfo { Round = _series.Round, BestOf = _series.Config.BestOf, Seed = _series.RoundSeed, Setups = _series.RoundSetups.ToArray() });
            OpenVolley();
        }

        private void OpenVolley()
        {
            _crew.OpenVolley();
            _phase = SalvoRoomPhase.Clock;
        }

        /// <summary>As the server: closes the desk, plays the volley at once, and hands its orders to the mirror.</summary>
        private void Fire(float now)
        {
            SalvoOrder[] human = _crew.CloseVolley();
            SalvoMatch m = _series.Match;
            int round = _series.Round, turn = m.Turn, t0 = m.Tick;
            _series.BeginVolley(human);
            while (!_series.VolleyDone) _series.Step();
            int n = _series.Players.Count;
            IReadOnlyList<SalvoOrder> orders = _series.LastOrders;
            var v = new SalvoVolleyInfo
            {
                Round = round, Turn = turn, Ticks = m.Tick - t0, HashAfter = m.StateHash(),
                Orders = Enumerable.Range(0, n).Select(i => i < orders.Count ? orders[i] : SalvoOrder.Skip).ToArray(),
                Outcomes = new byte[n], Words = new string[n], Replies = new string[n],
            };
            for (int i = 0; i < n; i++)
            {
                SalvoDeskResult r = _crew.LastResults?[i];
                if (r == null) { v.Outcomes[i] = SalvoOutcomes.Computer; v.Words[i] = ""; v.Replies[i] = ""; continue; }
                v.Outcomes[i] = (byte)r.Outcome;
                v.Words[i] = r.Outcome == SalvoDeskOutcome.Silent ? "" : _crew.Members[i].Said;
                v.Replies[i] = r.Translation != null && r.Translation.Ok ? r.Translation.Reply ?? "" : "";
            }
            OnVolley(v);
            _phase = SalvoRoomPhase.Flying;
            _flyUntil = now + v.Ticks * m.Config.TickSeconds + AfterVolleySeconds + (_series.Phase != SalvoSeriesPhase.Playing ? _series.Config.RoundOverSeconds : 0f);
        }

        public override void Say(string words, float now)
        {
            words = (words ?? "").Trim();
            if (words.Length == 0) return;
            if (_phase != SalvoRoomPhase.Clock || !_series.Match.Cannons[0].Alive || !_crew.Desk.CanSubmit(0, now)) { SetNote("the shot clock ran out: wait for the next volley", now); return; }
            LogMyWords(words);
            _ = _crew.SayAsync(0, words);
        }

        // Answers can come back on another thread: they wait here for the next frame.
        private readonly ConcurrentQueue<SalvoRadioInfo> _answers = new ConcurrentQueue<SalvoRadioInfo>();

        private void Answered(int player, string words, SalvoTranslation t) => _answers.Enqueue(new SalvoRadioInfo
        {
            Ok = t.Ok, Words = words, Reply = t.Reply ?? "", Error = t.Ok ? "" : t.Error ?? "", Angle = t.Aim.Angle, Power = t.Aim.Power,
        });

        public override void Hold(bool on) => _crew.Desk.Hold(0, on);

        public override void Skip() { if (CanSkip) _skip = true; }

        public override void PickItem(SalvoItem item)
        {
            if (_phase != SalvoRoomPhase.Clock || !SalvoItems.IsOrderable(item)) return;
            if (_series.Match.Cannons[0].Count(item) <= 0) { SetNote("you have none of those left", _clock()); return; }
            _crew.PickItem(0, item);
            Rebuild();
        }

        public override void Buy(SalvoItem item)
        {
            if (_phase != SalvoRoomPhase.Shop) return;
            int price = _series.Config.Price(item);
            if (price <= 0) return;
            if (_series.Players[0].Money < price) { SetNote("not enough money", _clock()); return; }
            if (!_series.Buy(0, item)) SetNote("you can't carry more of that", _clock());
            Rebuild();
        }

        public override void SetReady(bool ready) { if (_phase == SalvoRoomPhase.Shop) _ready = ready; }

        /// <summary>The panel as the server would send it to player 0.</summary>
        private void Rebuild()
        {
            float now = _clock();
            var s = new SalvoStateInfo { Phase = _phase, BestOf = _series.Config.BestOf, Round = _series.Round, Me = 0 };
            if (_phase == SalvoRoomPhase.Clock)
            {
                if (now < _crew.Desk.ClockEndsAt) s.SecondsLeft = _crew.Desk.ClockEndsAt - now;
                else { s.Phase = SalvoRoomPhase.Grace; s.SecondsLeft = Math.Max(0f, _crew.Desk.GraceEndsAt - now); }
            }
            SalvoMatch m = _series.Match;
            bool inPlay = _series.Phase == SalvoSeriesPhase.Playing && m != null;
            s.Turn = m?.Turn ?? 0;
            s.Wind = m?.Wind ?? 0f;
            s.Players = new SalvoPlayerInfo[_series.Players.Count];
            for (int i = 0; i < s.Players.Length; i++)
            {
                SalvoPlayer p = _series.Players[i];
                var x = new SalvoPlayerInfo
                {
                    Name = p.Name, Team = p.Team, Computer = p.IsComputer, Gunner = _gunners[i], Money = p.Money, Wins = p.Wins,
                    Shield = inPlay ? m.Cannons[i].Shield : p.PendingShield, Ordered = inPlay && !p.IsComputer && _crew.Desk.HasOrder(i), Connected = !p.IsComputer, Ready = i == 0 && _ready,
                };
                for (int k = 1; k < SalvoItems.Count; k++) x.Items[k] = inPlay ? m.Cannons[i].Count((SalvoItem)k) : p.Count((SalvoItem)k);
                x.TakeTotals(p);
                s.Players[i] = x;
            }
            s.AllIn = s.Phase == SalvoRoomPhase.Clock && inPlay && _crew.AllIn();
            s.RoundLimits = _series.RoundResults.Select(r => r.Reason == "turn limit" ? 1 : 0).ToArray();
            s.RoundWinners = _series.RoundResults.Select(r => r.Draw ? -1 : r.WinnerTeam).ToArray();
            s.Winner = _series.Over ? _series.WinnerTeam : -1;
            s.MyItem = _crew.Desk.ItemOf(0);
            SalvoAim aim = _crew.AimOf(0);
            s.MyAngle = aim.Angle; s.MyPower = aim.Power;
            State = s;
        }
    }
}
