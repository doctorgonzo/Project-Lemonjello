using System;
using System.Collections.Generic;
using System.IO;
using Coachbots.Api;
using Coachbots.Salvo;

namespace Coachbots.Net
{
    // SALVO online (step 4). A SALVO room streams no frames: the match is deterministic, so the server sends the round's
    // map seed and cannon setups once (SalvoRound), then every volley's orders as it fires (SalvoVolley). Each client
    // replays the volley on its own copy (SalvoMirror) and checks the state hash the server sends with it. Order words and
    // gunner replies stay with the player who gave them until the volley fires; the volley message then reveals them all.
    // Words go in the ordinary Order message; the gunner pick is PickBot with a gunner key ("" = random).

    /// <summary>What a SALVO room is doing, for the clock and panels.</summary>
    public enum SalvoRoomPhase : byte
    {
        /// <summary>No series: the room is waiting for its host.</summary>
        Waiting = 0,
        /// <summary>The shop is open before a round (until the clock runs out or every player is READY).</summary>
        Shop = 1,
        /// <summary>The shot clock is running: players speak to their gunners and pick weapons.</summary>
        Clock = 2,
        /// <summary>The clock ran out; the volley waits up to the grace for translations still on their way.</summary>
        Grace = 3,
        /// <summary>The volley fired: shells are in the air (clients replay it).</summary>
        Flying = 4,
        /// <summary>The series is over (the room waits for a new START).</summary>
        Over = 5,
    }

    /// <summary>A SALVO round began: with SalvoConfig's defaults, the seed and setups rebuild its match exactly.</summary>
    public sealed class SalvoRoundStartInfo
    {
        public int Round = 1, BestOf = 1, Seed;
        public SalvoCannonSetup[] Setups = Array.Empty<SalvoCannonSetup>();

        public SalvoMatch Build(SalvoConfig cfg = null) => new SalvoMatch(cfg ?? new SalvoConfig(), Seed, Setups);
    }

    /// <summary>Outcome code for a cannon run by a computer gunner (not a player's order desk).</summary>
    public static class SalvoOutcomes
    {
        public const byte Computer = 255;
    }

    /// <summary>One volley as it fired: every cannon's order, and each player's words and gunner reply, revealed.</summary>
    public sealed class SalvoVolleyInfo
    {
        public int Round, Turn;
        public SalvoOrder[] Orders = Array.Empty<SalvoOrder>();
        /// <summary>Per cannon: a SalvoDeskOutcome for players (Fired, Silent, Late, Failed), or SalvoOutcomes.Computer.</summary>
        public byte[] Outcomes = Array.Empty<byte>();
        /// <summary>Per cannon: the words that counted ("" for silence and computers) and the gunner's reply.</summary>
        public string[] Words = Array.Empty<string>(), Replies = Array.Empty<string>();
        /// <summary>Ticks the volley took, and the match's state hash once it was over.</summary>
        public int Ticks;
        public ulong HashAfter;
    }

    /// <summary>One player in the SALVO panel.</summary>
    public sealed class SalvoPlayerInfo
    {
        public string Name = "";
        public int Team = -1;
        public bool Computer;
        /// <summary>A gunner key (cocky_ace ...) for players, a sample gunner's name for computers.</summary>
        public string Gunner = "";
        public int Money, Wins;
        /// <summary>Shield bought for the coming round (shop), or the cannon's shield left (in play).</summary>
        public float Shield;
        /// <summary>Counts per item (index = (int)SalvoItem): bought (shop) or left on the cannon (in play). Basic reads 0.</summary>
        public int[] Items = new int[SalvoItems.Count];
        /// <summary>Has spoken to their gunner this volley (what they said stays hidden until it fires).</summary>
        public bool Ordered;
        public bool Connected;
        public bool Ready;
        /// <summary>What the last finished round paid them.</summary>
        public int PaidDamage, PaidKills, PaidSurvival;
        /// <summary>Series totals: damage dealt to enemies, cannons knocked out, shots fired, shots that hurt an enemy.</summary>
        public int Damage, Kills, Shots, Hits;

        /// <summary>A panel line's numbers from a series (the same for a local game and the server).</summary>
        public void TakeTotals(SalvoPlayer p)
        {
            PaidDamage = p.PaidDamage; PaidKills = p.PaidKills; PaidSurvival = p.PaidSurvival;
            Damage = (int)MathF.Round(p.Damage); Kills = p.Kills; Shots = p.Shots; Hits = p.Hits;
        }
    }

    /// <summary>The SALVO room as one viewer sees it: the public panel, plus their own gunner's aim and pick.</summary>
    public sealed class SalvoStateInfo
    {
        public SalvoRoomPhase Phase;
        public int Round, BestOf = 1, Turn;
        /// <summary>Seconds left on the shop clock, the shot clock or the grace.</summary>
        public float SecondsLeft;
        public float Wind;
        public SalvoPlayerInfo[] Players = Array.Empty<SalvoPlayerInfo>();
        /// <summary>Each finished round's winning team (a cannon index in free-for-all), or -1 for a drawn round.</summary>
        public int[] RoundWinners = Array.Empty<int>();
        /// <summary>For each finished round: 1 if it went to the volley limit (most health wins), else 0.</summary>
        public int[] RoundLimits = Array.Empty<int>();
        /// <summary>Every standing player's order is in: the volley fires in a moment, without waiting for the clock.</summary>
        public bool AllIn;
        /// <summary>The series winner's team once it is over; -1 while it runs or for a drawn series.</summary>
        public int Winner = -1;
        /// <summary>The viewer's own cannon (-1 for watchers), weapon pick, and their gunner's aim: what would fire right now.</summary>
        public int Me = -1;
        public SalvoItem MyItem;
        public float MyAngle, MyPower;
    }

    /// <summary>The gunner's answer to one player's words (to that player only).</summary>
    public sealed class SalvoRadioInfo
    {
        public bool Ok;
        public string Words = "", Reply = "", Error = "";
        /// <summary>The aim the gunner set (counts if the answer came back before the volley fired).</summary>
        public float Angle, Power;
        public int Milliseconds;
        /// <summary>Gunner orders this player has left this hour.</summary>
        public int OrdersLeft;
    }

    /// <summary>Encodes and decodes the SALVO messages (see Codec for the framing).</summary>
    public static class SalvoCodec
    {
        // client -> server
        public static byte[] PickItem(SalvoItem item) => Codec.Build(MsgType.SalvoPickItem, w => w.Write((byte)item));
        public static byte[] Buy(SalvoItem item) => Codec.Build(MsgType.SalvoBuy, w => w.Write((byte)item));

        public static byte[] Hold(bool on) => Codec.Build(MsgType.SalvoHold, w => w.Write(on));
        public static byte[] Resync() => Codec.Build(MsgType.SalvoResync);
        public static byte[] Skip() => Codec.Build(MsgType.SalvoSkip);

        // server -> client
        public static byte[] Round(SalvoRoundStartInfo r) => Codec.Build(MsgType.SalvoRound, w =>
        {
            w.Write(r.Round); w.Write(r.BestOf); w.Write(r.Seed);
            w.Write(r.Setups.Length);
            foreach (SalvoCannonSetup s in r.Setups)
            {
                Codec.WriteString(w, s.Name); w.Write(s.Team); w.Write(s.Shield); w.Write(s.Parachutes);
                WriteInts(w, s.Items);
            }
        });

        public static SalvoRoundStartInfo ReadRound(BinaryReader r)
        {
            var x = new SalvoRoundStartInfo { Round = r.ReadInt32(), BestOf = r.ReadInt32(), Seed = r.ReadInt32() };
            x.Setups = new SalvoCannonSetup[Count(r, 8)];
            for (int i = 0; i < x.Setups.Length; i++)
            {
                var s = new SalvoCannonSetup { Name = Codec.ReadString(r, 64) ?? "", Team = r.ReadInt32(), Shield = r.ReadSingle(), Parachutes = r.ReadInt32() };
                int[] items = ReadInts(r);
                Array.Copy(items, s.Items, Math.Min(items.Length, s.Items.Length));
                x.Setups[i] = s;
            }
            return x;
        }

        public static byte[] Volley(SalvoVolleyInfo v) => Codec.Build(MsgType.SalvoVolley, w =>
        {
            w.Write(v.Round); w.Write(v.Turn); w.Write(v.Ticks); w.Write(v.HashAfter);
            w.Write(v.Orders.Length);
            for (int i = 0; i < v.Orders.Length; i++)
            {
                SalvoOrder o = v.Orders[i];
                w.Write(o.Fire); w.Write(o.Angle); w.Write(o.Power); w.Write((byte)o.Item);
                w.Write(i < v.Outcomes.Length ? v.Outcomes[i] : SalvoOutcomes.Computer);
                Codec.WriteString(w, i < v.Words.Length ? v.Words[i] ?? "" : "");
                Codec.WriteString(w, i < v.Replies.Length ? v.Replies[i] ?? "" : "");
            }
        });

        public static SalvoVolleyInfo ReadVolley(BinaryReader r)
        {
            var v = new SalvoVolleyInfo { Round = r.ReadInt32(), Turn = r.ReadInt32(), Ticks = r.ReadInt32(), HashAfter = r.ReadUInt64() };
            int n = Count(r, 8);
            v.Orders = new SalvoOrder[n]; v.Outcomes = new byte[n]; v.Words = new string[n]; v.Replies = new string[n];
            for (int i = 0; i < n; i++)
            {
                v.Orders[i] = new SalvoOrder { Fire = r.ReadBoolean(), Angle = r.ReadSingle(), Power = r.ReadSingle(), Item = (SalvoItem)r.ReadByte() };
                v.Outcomes[i] = r.ReadByte();
                v.Words[i] = Codec.ReadString(r, 1024) ?? "";
                v.Replies[i] = Codec.ReadString(r, 1024) ?? "";
            }
            return v;
        }

        public static byte[] State(SalvoStateInfo s) => Codec.Build(MsgType.SalvoState, w =>
        {
            w.Write((byte)s.Phase); w.Write(s.Round); w.Write(s.BestOf); w.Write(s.Turn); w.Write(s.SecondsLeft); w.Write(s.Wind);
            w.Write(s.Players.Length);
            foreach (SalvoPlayerInfo p in s.Players)
            {
                Codec.WriteString(w, p.Name); w.Write(p.Team); w.Write(p.Computer); Codec.WriteString(w, p.Gunner);
                w.Write(p.Money); w.Write(p.Wins); w.Write(p.Shield); WriteInts(w, p.Items);
                w.Write(p.Ordered); w.Write(p.Connected); w.Write(p.Ready);
                w.Write(p.PaidDamage); w.Write(p.PaidKills); w.Write(p.PaidSurvival);
                w.Write(p.Damage); w.Write(p.Kills); w.Write(p.Shots); w.Write(p.Hits);
            }
            WriteInts(w, s.RoundWinners); WriteInts(w, s.RoundLimits); w.Write(s.AllIn);
            w.Write(s.Winner); w.Write(s.Me); w.Write((byte)s.MyItem); w.Write(s.MyAngle); w.Write(s.MyPower);
        });

        public static SalvoStateInfo ReadState(BinaryReader r)
        {
            var s = new SalvoStateInfo
            {
                Phase = (SalvoRoomPhase)r.ReadByte(), Round = r.ReadInt32(), BestOf = r.ReadInt32(), Turn = r.ReadInt32(), SecondsLeft = r.ReadSingle(), Wind = r.ReadSingle(),
            };
            s.Players = new SalvoPlayerInfo[Count(r, 8)];
            for (int i = 0; i < s.Players.Length; i++)
            {
                var p = new SalvoPlayerInfo
                {
                    Name = Codec.ReadString(r, 64) ?? "", Team = r.ReadInt32(), Computer = r.ReadBoolean(), Gunner = Codec.ReadString(r, 64) ?? "",
                    Money = r.ReadInt32(), Wins = r.ReadInt32(), Shield = r.ReadSingle(), Items = ReadInts(r),
                    Ordered = r.ReadBoolean(), Connected = r.ReadBoolean(), Ready = r.ReadBoolean(),
                    PaidDamage = r.ReadInt32(), PaidKills = r.ReadInt32(), PaidSurvival = r.ReadInt32(),
                    Damage = r.ReadInt32(), Kills = r.ReadInt32(), Shots = r.ReadInt32(), Hits = r.ReadInt32(),
                };
                s.Players[i] = p;
            }
            s.RoundWinners = ReadInts(r); s.RoundLimits = ReadInts(r); s.AllIn = r.ReadBoolean();
            s.Winner = r.ReadInt32(); s.Me = r.ReadInt32(); s.MyItem = (SalvoItem)r.ReadByte(); s.MyAngle = r.ReadSingle(); s.MyPower = r.ReadSingle();
            return s;
        }

        public static byte[] Radio(SalvoRadioInfo x) => Codec.Build(MsgType.SalvoRadio, w =>
        {
            w.Write(x.Ok); Codec.WriteString(w, x.Words); Codec.WriteString(w, x.Reply); Codec.WriteString(w, x.Error);
            w.Write(x.Angle); w.Write(x.Power); w.Write(x.Milliseconds); w.Write(x.OrdersLeft);
        });

        public static SalvoRadioInfo ReadRadio(BinaryReader r) => new SalvoRadioInfo
        {
            Ok = r.ReadBoolean(), Words = Codec.ReadString(r, 1024) ?? "", Reply = Codec.ReadString(r, 1024) ?? "", Error = Codec.ReadString(r, 1024) ?? "",
            Angle = r.ReadSingle(), Power = r.ReadSingle(), Milliseconds = r.ReadInt32(), OrdersLeft = r.ReadInt32(),
        };

        private static void WriteInts(BinaryWriter w, int[] xs)
        {
            xs ??= Array.Empty<int>();
            w.Write(xs.Length);
            foreach (int x in xs) w.Write(x);
        }

        private static int[] ReadInts(BinaryReader r)
        {
            var xs = new int[Count(r, 64)];
            for (int i = 0; i < xs.Length; i++) xs[i] = r.ReadInt32();
            return xs;
        }

        private static int Count(BinaryReader r, int max)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > max) throw new InvalidDataException("bad count");
            return n;
        }
    }

    /// <summary>
    /// The client's copy of a SALVO round: built from SalvoRound, then each SalvoVolley is replayed tick by tick (Advance,
    /// for the viewer at 60 ticks a second) or all at once (CatchUp, for someone joining mid-round). After each volley the
    /// state hash is compared with the server's; a mismatch sets Desynced, and the
    /// screens then ask the server for the round again.
    /// </summary>
    public sealed class SalvoMirror
    {
        private readonly Queue<SalvoVolleyInfo> _queue = new Queue<SalvoVolleyInfo>();

        public SalvoRoundStartInfo Round { get; }
        public SalvoMatch Match { get; }
        /// <summary>The volley being replayed, or null between volleys.</summary>
        public SalvoVolleyInfo Current { get; private set; }
        public int VolleysPlayed { get; private set; }
        public bool Desynced { get; private set; }
        /// <summary>Volleys received but not started yet.</summary>
        public int Queued => _queue.Count;

        public SalvoMirror(SalvoRoundStartInfo round, SalvoConfig cfg = null)
        {
            Round = round ?? throw new ArgumentNullException(nameof(round));
            Match = round.Build(cfg);
        }

        /// <summary>Queues a volley (volleys of another round are ignored).</summary>
        public void Push(SalvoVolleyInfo v)
        {
            if (v != null && v.Round == Round.Round) _queue.Enqueue(v);
        }

        /// <summary>One tick: starts the next queued volley if none is flying. False when there is nothing to play.</summary>
        public bool Advance()
        {
            if (Current == null)
            {
                if (_queue.Count == 0 || Match.RoundOver) return false;
                Current = _queue.Dequeue();
                Match.BeginVolley(Current.Orders);
                if (Match.VolleyDone) { Finish(); return true; }
            }
            Match.Step();
            if (Match.VolleyDone) Finish();
            return true;
        }

        /// <summary>Plays everything queued at once.</summary>
        public void CatchUp()
        {
            while (Advance()) { }
        }

        private void Finish()
        {
            if (Match.StateHash() != Current.HashAfter) Desynced = true;
            VolleysPlayed++;
            Current = null;
        }
    }
}
