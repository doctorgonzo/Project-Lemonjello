using System;
using System.Collections.Generic;

namespace Coachbots.Punch
{
    /// <summary>One stretch of the fight on one plan, and what came of it.</summary>
    public struct CoachingRow
    {
        public int Round, RoundTick, FromTick, ToTick;
        public PunchOrders Orders;
        public int Landed, Taken, CountersTaken, CountersLanded, KnockdownsScored, KnockdownsTaken;
        public float Dealt, Received;
        /// <summary>1: it worked, -1: it hurt you, 0: about even.</summary>
        public int Verdict;
        public string Note;
    }

    /// <summary>
    /// The coaching report (phase 8): every plan the coach gave, on a timeline, next to what happened while the fighter
    /// fought on it ("PRESSURE at R2 1:12: landed 9, took 14, ate 3 counters"). Engine-free, from the match's order log
    /// and events. Plans that only lasted a moment (a quick correction) fold into the one that replaced them.
    /// </summary>
    public static class PunchCoaching
    {
        public const float MinSeconds = 4f;

        public static List<CoachingRow> Build(PunchMatch m, int fighter)
        {
            var changes = new List<OrderChange>();
            foreach (OrderChange c in m.OrderLog) if (c.Fighter == fighter) changes.Add(c);
            int end = m.Tick + 1;
            int min = (int)(MinSeconds * m.Config.TickRate);
            // Fold away the momentary ones: a plan replaced within a few seconds never really got tried.
            for (int i = changes.Count - 2; i >= 0; i--)
                if (changes[i + 1].Tick - changes[i].Tick < min) { OrderChange keep = changes[i + 1]; keep.Round = changes[i].Round; keep.RoundTick = changes[i].RoundTick; keep.Tick = changes[i].Tick; changes[i] = keep; changes.RemoveAt(i + 1); }
            // Two in a row that are the same plan (said again) are one stretch.
            for (int i = changes.Count - 1; i > 0; i--)
                if (Same(changes[i].Orders, changes[i - 1].Orders)) changes.RemoveAt(i);

            var rows = new List<CoachingRow>(changes.Count);
            for (int i = 0; i < changes.Count; i++)
            {
                int from = changes[i].Tick, to = i + 1 < changes.Count ? changes[i + 1].Tick : end;
                if (to <= from) continue;
                var r = new CoachingRow { Round = changes[i].Round, RoundTick = changes[i].RoundTick, FromTick = from, ToTick = to, Orders = changes[i].Orders };
                foreach (PunchEvent e in m.Events)
                {
                    if (e.Tick < from || e.Tick >= to) continue;
                    switch (e.Type)
                    {
                        case PunchEventType.Landed:
                            if (e.Fighter == fighter) { r.Landed++; r.Dealt += e.Value; } else { r.Taken++; r.Received += e.Value; }
                            break;
                        case PunchEventType.Countered:
                            if (e.Fighter == fighter) r.CountersLanded++; else r.CountersTaken++;
                            break;
                        case PunchEventType.Knockdown:
                            if (e.Fighter == fighter) r.KnockdownsTaken++; else r.KnockdownsScored++;
                            break;
                    }
                }
                // A knockdown counts as a fifth of a fighter's health (was a flat 6 before heavy hands, 2026-12-17, when it no longer outweighed a few jabs).
                float score = r.Dealt - r.Received + 0.2f * m.Config.MaxHealth * (r.KnockdownsScored - r.KnockdownsTaken);
                float scale = MathF.Max(4f, (r.Dealt + r.Received) * 0.1f);
                r.Verdict = score > scale ? 1 : score < -scale ? -1 : 0;
                r.Note = Note(r);
                rows.Add(r);
            }
            return rows;
        }

        /// <summary>"R2 1:12" (the round, and the time gone in it).</summary>
        public static string When(PunchMatch m, CoachingRow r)
        {
            int s = r.RoundTick / m.Config.TickRate;
            return $"R{r.Round} {s / 60}:{s % 60:00}";
        }

        private static string Note(in CoachingRow r)
        {
            var parts = new List<string> { $"LANDED {r.Landed}", $"TOOK {r.Taken}" };
            if (r.CountersTaken >= 2) parts.Add($"ATE {r.CountersTaken} COUNTERS");
            if (r.CountersLanded >= 2) parts.Add($"{r.CountersLanded} COUNTERS LANDED");
            if (r.KnockdownsScored > 0) parts.Add(r.KnockdownsScored == 1 ? "SCORED A KNOCKDOWN" : $"SCORED {r.KnockdownsScored} KNOCKDOWNS");
            if (r.KnockdownsTaken > 0) parts.Add(r.KnockdownsTaken == 1 ? "GOT DROPPED" : $"DROPPED {r.KnockdownsTaken} TIMES");
            return string.Join(" · ", parts);
        }

        private static bool Same(PunchOrders a, PunchOrders b) =>
            a.Guard == b.Guard && a.Aggression == b.Aggression && a.Target == b.Target && a.Range == b.Range && a.Tempo == b.Tempo && a.Head == b.Head && a.Focus == b.Focus && a.GetUpAtCount == b.GetUpAtCount && a.Dirty == b.Dirty && a.Foul == b.Foul
            && a.Combo == b.Combo && a.Pattern == b.Pattern && a.Showboat == b.Showboat;
    }
}
