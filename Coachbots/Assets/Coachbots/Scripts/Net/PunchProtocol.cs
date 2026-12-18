using System;
using System.Collections.Generic;
using System.IO;
using Coachbots.Punch;

namespace Coachbots.Net
{
    // Punch! online (phase 8). Like SALVO, a Punch! room streams no frames: the fight is deterministic, so the server
    // sends the fight's seed and fighters once (PunchStart), then every plan as the match takes it (PunchOrders, with the
    // tick it went in at), and a clock now and then (PunchClock: the tick to play up to, and the state hash there). Each
    // client replays the fight on its own copy (PunchMirror). Every corner is heard by everyone in the room (PunchCorner):
    // the coach's words, the fighter's answer, the computer corner's barks. Words go in the ordinary Order message, and
    // the server reads them in-round as a shout and before the bell or between rounds as stool talk.

    /// <summary>What a Punch! room is doing.</summary>
    public enum PunchRoomPhase : byte
    {
        Waiting = 0,
        /// <summary>Before the first bell: both corners talk the plan through.</summary>
        PreFight = 1,
        Fighting = 2,
        /// <summary>Between rounds: on the stools, talking.</summary>
        Break = 3,
        Over = 4,
    }

    /// <summary>A Punch! fight began: the seed, the rules and the two fighters rebuild its match exactly.</summary>
    public sealed class PunchStartInfo
    {
        public int Seed;
        public bool Title;
        public string[] Names = { "", "" };
        /// <summary>Each fighter's style (PunchOpponents ids; "standard" for an ordinary fighter).</summary>
        public string[] Styles = { "standard", "standard" };
        /// <summary>Each fighter's coach: an account id, or null for the computer's corner.</summary>
        public string[] Owners = { null, null };

        public PunchMatch Build(PunchConfig cfg = null) =>
            new PunchMatch(cfg ?? new PunchConfig(), Seed, new PunchOrders(), new PunchOrders(), Title, Names[0], Names[1],
                PunchOpponents.ById(Styles[0]), PunchOpponents.ById(Styles[1]), PunchReferee.KindFor(Seed));
    }

    /// <summary>Where the server's fight is: play up to Tick (Round is the round being fought or about to start).</summary>
    public sealed class PunchClockInfo
    {
        public PunchRoomPhase Phase;
        public int Tick, Round;
        /// <summary>Seconds left before the bell (pre-fight and between rounds).</summary>
        public float SecondsLeft;
        /// <summary>The match's state hash at Tick (0 when not sent).</summary>
        public ulong Hash;
        /// <summary>The whole fight state at Tick (PunchMatch.WriteState), for a copy that has drifted; empty when not sent.</summary>
        public byte[] State = Array.Empty<byte>();
    }

    /// <summary>How a plan went into the fight on the server, so a copy can put it in at the same moment.</summary>
    public enum PunchOrdersKind : byte
    {
        /// <summary>Mid-round: took effect as tick Tick was played.</summary>
        AtTick = 0,
        /// <summary>On the stool or before the first bell: given at Tick in round Round, in effect at once.</summary>
        Stool = 1,
        /// <summary>A shout still on its way at the end of a round: took effect at the bell that started round Round.</summary>
        RoundStart = 2,
    }

    /// <summary>A plan going into the fight: whose, when, and what.</summary>
    public sealed class PunchOrdersInfo
    {
        public int Fighter, Tick, Round;
        public PunchOrdersKind Kind;
        /// <summary>The fighter's last order tick on the server (for the cooldown on screen).</summary>
        public int LastOrderTick;
        public PunchOrders Orders = new PunchOrders();
    }

    /// <summary>Something said in a corner, for everyone: the coach's words, the fighter's answer, or a computer bark.</summary>
    public sealed class PunchCornerInfo
    {
        public int Fighter;
        public string Words = "", Say = "", Phonemes = "";
        /// <summary>The fighter's quick in-round answer (a PunchReply), or NoReply.</summary>
        public byte Reply = NoReply;
        public bool Between, Computer;
        public const byte NoReply = 255;
    }

    public static class PunchCodec
    {
        public static byte[] Start(PunchStartInfo s) => Codec.Build(MsgType.PunchStart, w =>
        {
            w.Write(s.Seed); w.Write(s.Title);
            for (int i = 0; i < 2; i++) { Codec.WriteString(w, s.Names[i]); Codec.WriteString(w, s.Styles[i]); Codec.WriteString(w, s.Owners[i]); }
        });

        public static PunchStartInfo ReadStart(BinaryReader r)
        {
            var s = new PunchStartInfo { Seed = r.ReadInt32(), Title = r.ReadBoolean() };
            for (int i = 0; i < 2; i++) { s.Names[i] = Codec.ReadString(r, 64) ?? ""; s.Styles[i] = Codec.ReadString(r, 32) ?? "standard"; s.Owners[i] = Codec.ReadString(r, 128); }
            return s;
        }

        public static byte[] Clock(PunchClockInfo c) => Codec.Build(MsgType.PunchClock, w =>
        {
            w.Write((byte)c.Phase); w.Write(c.Tick); w.Write(c.Round); w.Write(c.SecondsLeft); w.Write(c.Hash);
            w.Write(c.State.Length); w.Write(c.State);
        });

        public const int MaxStateBytes = 4096;

        public static PunchClockInfo ReadClock(BinaryReader r)
        {
            var c = new PunchClockInfo { Phase = (PunchRoomPhase)r.ReadByte(), Tick = r.ReadInt32(), Round = r.ReadInt32(), SecondsLeft = r.ReadSingle(), Hash = r.ReadUInt64() };
            int n = r.ReadInt32();
            if (n < 0 || n > MaxStateBytes) throw new InvalidDataException("bad Punch! state");
            c.State = r.ReadBytes(n);
            return c;
        }

        /// <summary>The fight's state as the clock carries it.</summary>
        public static byte[] StateOf(PunchMatch m)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms)) m.WriteState(w);
            return ms.ToArray();
        }

        public static byte[] Orders(PunchOrdersInfo o) => Codec.Build(MsgType.PunchOrders, w =>
        {
            w.Write(o.Fighter); w.Write(o.Tick); w.Write(o.Round); w.Write((byte)o.Kind); w.Write(o.LastOrderTick);
            WriteOrders(w, o.Orders);
        });

        public static PunchOrdersInfo ReadOrders(BinaryReader r) =>
            new PunchOrdersInfo
            {
                Fighter = Math.Clamp(r.ReadInt32(), 0, 1), Tick = r.ReadInt32(), Round = r.ReadInt32(), Kind = (PunchOrdersKind)Math.Min(r.ReadByte(), (byte)2),
                LastOrderTick = r.ReadInt32(), Orders = ReadOrdersBody(r),
            };

        public static byte[] Corner(PunchCornerInfo c) => Codec.Build(MsgType.PunchCorner, w =>
        {
            w.Write(c.Fighter); Codec.WriteString(w, c.Words); Codec.WriteString(w, c.Say); Codec.WriteString(w, c.Phonemes);
            w.Write(c.Reply); w.Write(c.Between); w.Write(c.Computer);
        });

        public static PunchCornerInfo ReadCorner(BinaryReader r) => new PunchCornerInfo
        {
            Fighter = r.ReadInt32(), Words = Codec.ReadString(r, 1024) ?? "", Say = Codec.ReadString(r, 400) ?? "", Phonemes = Codec.ReadString(r, 1200) ?? "",
            Reply = r.ReadByte(), Between = r.ReadBoolean(), Computer = r.ReadBoolean(),
        };

        private static void WriteOrders(BinaryWriter w, PunchOrders o)
        {
            w.Write((byte)o.Guard); w.Write((byte)o.Aggression); w.Write((byte)o.Target); w.Write((byte)o.Range);
            w.Write((byte)o.Tempo); w.Write((byte)o.Focus); w.Write(o.GetUpAtCount); w.Write((byte)o.Head);
            w.Write((byte)o.Dirty); w.Write((byte)o.Foul); w.Write((byte)o.Complain); // protocol 11 (phase 10)
            w.Write(o.Showboat); // protocol 12 (phase 12)
            w.Write((byte)o.Combo); w.Write(o.Pattern); // protocol 14 (combinations)
        }

        private static PunchOrders ReadOrdersBody(BinaryReader r)
        {
            var o = new PunchOrders
            {
                Guard = Clamp<Guard>(r.ReadByte()), Aggression = Clamp<Aggression>(r.ReadByte()), Target = Clamp<Target>(r.ReadByte()),
                Range = Clamp<RangePref>(r.ReadByte()), Tempo = Clamp<Tempo>(r.ReadByte()), Focus = Clamp<Focus>(r.ReadByte()),
            };
            o.GetUpAtCount = Math.Clamp(r.ReadInt32(), 0, 9);
            byte head = r.ReadByte(); // protocol 10 (phase 9)
            o.Head = head <= (byte)HeadMove.Weave ? (HeadMove)head : HeadMove.Move;
            byte dirty = r.ReadByte(), foul = r.ReadByte(), complain = r.ReadByte(); // protocol 11 (phase 10)
            o.Dirty = dirty <= (byte)DirtyLevel.Dirty ? (DirtyLevel)dirty : DirtyLevel.Clean;
            o.Foul = foul <= (byte)FoulKind.Any && foul != 0 ? (FoulKind)foul : FoulKind.Any;
            o.Complain = complain <= (byte)FoulKind.Any ? (FoulKind)complain : FoulKind.None;
            o.Showboat = r.ReadBoolean(); // protocol 12 (phase 12)
            byte combo = r.ReadByte(); // protocol 14 (combinations)
            o.Combo = combo <= (byte)ComboStyle.Combos ? (ComboStyle)combo : ComboStyle.Mixed;
            o.Pattern = PunchOrders.CleanPattern(r.ReadInt32());
            return o;
        }

        private static T Clamp<T>(byte b) where T : struct, Enum => Enum.IsDefined(typeof(T), (int)b) ? (T)Enum.ToObject(typeof(T), b) : default;
    }

    /// <summary>
    /// A client's copy of the server's fight (Punch! online). Plans arrive with the tick they went in at; the clock says
    /// how far to play. Plays deterministically to the same state, and reports when its hash disagrees with the server's.
    /// </summary>
    public sealed class PunchMirror
    {
        public PunchMatch Match { get; }
        public PunchStartInfo Start { get; }
        /// <summary>Hash checks that disagreed (each one loads the server's state: the copy drifts on another runtime).</summary>
        public int OutOfStep { get; private set; }
        /// <summary>Times the copy loaded the server's state (drifted, or too far behind to play the gap).</summary>
        public int Loaded { get; private set; }
        /// <summary>More ticks behind than this and the copy jumps to the server's state instead of playing the gap.</summary>
        public int JumpBehind = 240;
        public int Checked { get; private set; }

        private readonly List<PunchOrdersInfo> _pending = new List<PunchOrdersInfo>();

        public PunchMirror(PunchStartInfo start, PunchConfig cfg = null)
        {
            Start = start;
            Match = start.Build(cfg);
        }

        public void Add(PunchOrdersInfo o) => _pending.Add(o);

        /// <summary>The newest clock from the server.</summary>
        public PunchClockInfo Clock { get; private set; } = new PunchClockInfo { Phase = PunchRoomPhase.PreFight, Round = 1 };

        public void SetClock(PunchClockInfo c) => Clock = c;

        /// <summary>Ticks the copy is behind the server's clock (0 in the break).</summary>
        public int Behind => Match.Phase == PunchPhase.Fighting && Match.Round == Clock.Round ? Math.Max(0, Clock.Tick - Match.Tick) : 0;

        /// <summary>
        /// Plays toward the server's clock: at most <paramref name="maxSteps"/> ticks (the viewer's pace), into the next
        /// round once the server has rung its bell, and checks the state hash whenever it lands on the clock's tick.
        /// </summary>
        public int Advance(int maxSteps = int.MaxValue)
        {
            PunchClockInfo c = Clock;
            int steps = 0;
            while (!Match.IsOver)
            {
                ApplyStool();
                if (Match.Phase == PunchPhase.BetweenRounds)
                {
                    if (c.Round <= Match.Round) break; // still on the stools
                    foreach (PunchOrdersInfo o in Take(x => x.Kind == PunchOrdersKind.RoundStart && x.Round == Match.Round + 1))
                        Match.ScheduleOrders(o.Fighter, o.Orders, Match.Tick + 1, o.LastOrderTick);
                    Match.StartNextRound();
                    continue;
                }
                if (Match.Tick >= c.Tick || steps >= maxSteps) break;
                foreach (PunchOrdersInfo o in Take(x => x.Kind == PunchOrdersKind.AtTick && x.Tick == Match.Tick + 1))
                    Match.ScheduleOrders(o.Fighter, o.Orders, o.Tick, o.LastOrderTick);
                Match.Step();
                steps++;
            }
            ApplyStool();
            // Far behind (joined late, or the view was away): jump. Stuck (the copy's round ended, or its fight did,
            // where the server's didn't) or off by a bit: load the server's state.
            bool far = Match.Round < c.Round || (Match.Round == c.Round && c.Tick - Match.Tick > JumpBehind);
            bool stuck = steps < maxSteps && Match.Tick < c.Tick;
            bool onIt = Match.Tick == c.Tick && Match.Round == c.Round;
            if (c.State.Length > 0 && (far || stuck || (onIt && c.Hash != 0 && Match.StateHash() != c.Hash && _checkedTick != c.Tick + c.Round * 1_000_000)))
            {
                if (onIt) { Checked++; OutOfStep++; _checkedTick = c.Tick + c.Round * 1_000_000; }
                Load(c);
            }
            // Anything the copy has already played past can never go in now (it can't happen with messages in order).
            _pending.RemoveAll(o => o.Kind == PunchOrdersKind.AtTick && o.Tick <= Match.Tick && o.Round <= Match.Round);
            if (c.Hash != 0 && Match.Tick == c.Tick && Match.Round == c.Round && _checkedTick != c.Tick + c.Round * 1_000_000)
            {
                _checkedTick = c.Tick + c.Round * 1_000_000;
                Checked++;
                if (Match.StateHash() != c.Hash) OutOfStep++;
            }
            return steps;
        }

        private int _checkedTick = -1;

        private void Load(PunchClockInfo c)
        {
            try
            {
                using var r = new BinaryReader(new MemoryStream(c.State));
                Match.ReadState(r);
                Loaded++;
            }
            catch (Exception) { } // a bad state: keep playing the copy
        }

        private void ApplyStool()
        {
            bool stool = Match.Phase == PunchPhase.BetweenRounds || (Match.Phase == PunchPhase.Fighting && Match.Tick == 0);
            if (!stool) return;
            foreach (PunchOrdersInfo o in Take(x => x.Kind == PunchOrdersKind.Stool && x.Tick == Match.Tick && x.Round == Match.Round))
                Match.GiveOrders(o.Fighter, o.Orders, out _);
        }

        private List<PunchOrdersInfo> Take(Predicate<PunchOrdersInfo> which)
        {
            var due = _pending.FindAll(which);
            if (due.Count > 0) _pending.RemoveAll(which);
            return due;
        }
    }
}
