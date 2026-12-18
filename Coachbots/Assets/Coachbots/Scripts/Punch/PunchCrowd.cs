using System;
using System.IO;

namespace Coachbots.Punch
{
    /// <summary>
    /// The house (phase 12): who the crowd is behind, how loud it is, and who it's booing. It lives in the fight, not the
    /// viewer, because a fighter with the house behind him gets a small lift (designer's call), so it must be the same
    /// everywhere the fight is played: the pricing sims, an online mirror, a replay. No random numbers: it only reads
    /// what happened.
    ///
    /// Big moments start a surge: a knockdown can carry everyone but the other man's diehards for a while. Then it
    /// settles, and about one convert in five stays. The house turns angry at fouls the ref missed, stalling, bad calls
    /// and showboating; all of it can add up to the whole house booing, rarely.
    /// </summary>
    public sealed class PunchCrowd
    {
        /// <summary>Each side's diehards (share of the house): they never leave him.</summary>
        public const float Diehards = 0.12f;
        public const float StartBase = 0.36f;
        /// <summary>The share of the house behind a fighter before he feels it.</summary>
        public const float LiftFrom = 0.65f;

        /// <summary>Who's behind each fighter when nothing's happening (moves a little after each surge).</summary>
        public readonly float[] Base = { StartBase, StartBase };
        /// <summary>The share of the house behind each fighter right now (the rest are neutral).</summary>
        public readonly float[] Support = { StartBase, StartBase };
        /// <summary>How much of the house is booing each fighter, 0-1.</summary>
        public readonly float[] Anger = new float[2];
        /// <summary>The house booing the referee (bad calls, fouls he keeps missing), 0-1.</summary>
        public float RefAnger;
        /// <summary>Bored, 0-1: past half it's the slow handclap; near the top, the boos.</summary>
        public float Dull;
        /// <summary>How loud it is, 0-1.</summary>
        public float Heat = 0.2f;
        /// <summary>The surge on now: whose, how strong (0-1), and ticks left at full strength (it fades after).</summary>
        public int SurgeSide = -1;
        public float SurgeStrength;
        public int SurgeTicks;
        /// <summary>Counts of surges and whole-house turns started (for the viewer's cues and the checks).</summary>
        public int Surges, Turns;
        /// <summary>The tick the latest surge started and the kind of moment (for the camera cut and the wave of colour).</summary>
        public int SurgeAt = -1;
        public PunchEventType SurgeCause;
        /// <summary>The fighter the latest surge came from (the crowd nearest him goes first).</summary>
        public int SurgeFrom = -1;

        private readonly float[] _recent = new float[2]; // landed lately (fades over 2 s): flurries
        private float _output;                            // punches thrown lately, both (fades over 10 s): stalling
        private int _flurryReadyAt;
        private bool _wasTurned;
        private int _seen;

        /// <summary>The share of the house angry at someone right now (fighter, both, or the ref), 0-1.</summary>
        public float Angry => Math.Clamp(MathF.Max(RefAnger, MathF.Max(Dull > 0.8f ? (Dull - 0.8f) * 5f : 0f, Booing(0) + Booing(1))), 0f, 1f);
        /// <summary>The share booing fighter <paramref name="side"/>: his own fans don't.</summary>
        public float Booing(int side) => MathF.Min(Anger[side], 1f - Support[side]);
        /// <summary>Neutral: neither side's.</summary>
        public float Neutral => MathF.Max(0f, 1f - Support[0] - Support[1]);
        public bool SlowHandclap => Dull > 0.5f;

        /// <summary>How far the house is behind fighter <paramref name="side"/> for the lift, 0-1 (none if it's booing him).</summary>
        public float Behind(int side)
        {
            // Only while the house is on its feet for him (a surge), not for a steady lead: a lift for whoever's ahead
            // snowballed and killed comebacks.
            if (SurgeSide != side) return 0f;
            float behind = Math.Clamp((Support[side] - LiftFrom) / (1f - Diehards - LiftFrom), 0f, 1f);
            return behind * (1f - Math.Clamp(Anger[side], 0f, 1f));
        }

        /// <summary>Once a tick, after the fight's events for the tick are in.</summary>
        public void Update(PunchMatch m, float dt)
        {
            var ev = m.Events;
            for (; _seen < ev.Count; _seen++) React(m, ev, _seen);

            float fighting = m.Phase == PunchPhase.Fighting ? 1f : 0f;
            for (int i = 0; i < 2; i++) _recent[i] *= MathF.Exp(-dt / 2f);
            _output *= MathF.Exp(-dt / 10f);

            // Stalling: under about one punch every two seconds between them, the house gets bored (it takes ten
            // seconds of nothing to get going). Action wipes it fast. Clinches count as nothing.
            if (fighting > 0f && m.Fighters[0].State != FighterState.Down && m.Fighters[1].State != FighterState.Down && m.Ref.TimeTicks == 0)
            {
                float rate = _output / 10f; // punches a second, roughly
                if (rate < 0.55f) Dull = MathF.Min(1f, Dull + dt / 24f * (1f - rate / 0.55f + 0.2f));
                else Dull = MathF.Max(0f, Dull - dt * (rate - 0.55f) * 0.25f);
            }
            if (Dull > 0.8f) { Anger[0] = MathF.Max(Anger[0], (Dull - 0.8f) * 3f); Anger[1] = MathF.Max(Anger[1], (Dull - 0.8f) * 3f); }

            // The surge: full strength for its time, then it fades over six seconds; at the end some converts stay.
            if (SurgeSide >= 0)
            {
                if (SurgeTicks > 0) SurgeTicks--;
                else
                {
                    SurgeStrength -= dt / 6f;
                    if (SurgeStrength <= 0f) EndSurge();
                }
            }

            // Where the house wants to be: its base, or carried by the surge.
            int s = SurgeSide;
            float k = s >= 0 ? MathF.Max(0f, SurgeStrength) : 0f;
            float t0, t1;
            if (s >= 0)
            {
                int o = 1 - s;
                float ts = Base[s] + k * (1f - Diehards - Base[s]);
                float to = Diehards + (Base[o] - Diehards) * (1f - k);
                t0 = s == 0 ? ts : to; t1 = s == 0 ? to : ts;
            }
            else { t0 = Base[0]; t1 = Base[1]; }
            // Booing costs a fighter his fair-weather fans (not the diehards).
            t0 = MathF.Max(Diehards, t0 - 0.25f * Math.Clamp(Anger[0], 0f, 1f) * (t0 - Diehards));
            t1 = MathF.Max(Diehards, t1 - 0.25f * Math.Clamp(Anger[1], 0f, 1f) * (t1 - Diehards));
            float rateIn = 1f - MathF.Exp(-dt / (s >= 0 && SurgeTicks > 0 ? 1.5f : 6f));
            Support[0] += (t0 - Support[0]) * rateIn;
            Support[1] += (t1 - Support[1]) * rateIn;

            // Anger lingers (a quarter-minute or so); the ref's longest.
            for (int i = 0; i < 2; i++) Anger[i] = MathF.Max(0f, Anger[i] - dt / 14f);
            RefAnger = MathF.Max(0f, RefAnger - dt / (m.IsOver ? 60f : 35f));

            // Loud: the action, the surge, the anger; quieter in the break.
            float floor = 0.15f + 0.5f * k + 0.5f * Angry + 0.2f * MathF.Max(0f, Dull - 0.5f);
            Heat = MathF.Max(floor * (fighting > 0f ? 1f : 0.6f), Heat * MathF.Exp(-dt / 4f));
            Heat = Math.Clamp(Heat, 0f, 1f);

            bool turned = Angry > 0.75f;
            if (turned && !_wasTurned) Turns++;
            _wasTurned = turned;
        }

        private void React(PunchMatch m, System.Collections.Generic.IReadOnlyList<PunchEvent> ev, int i)
        {
            PunchEvent e = ev[i];
            int f = e.Fighter;
            switch (e.Type)
            {
                case PunchEventType.Thrown:
                    _output += 1f;
                    break;
                case PunchEventType.Landed:
                    if (f < 0) break;
                    _recent[f] += 1f;
                    Heat = MathF.Min(1f, Heat + 0.015f + 0.006f * e.Value);
                    Dull = MathF.Max(0f, Dull - 0.02f);
                    // A flurry: four or more landed in a couple of seconds, well ahead of the other man.
                    if (_recent[f] >= 4f && _recent[f] - _recent[1 - f] >= 3f && e.Tick >= _flurryReadyAt)
                    {
                        _flurryReadyAt = e.Tick + 8 * m.Config.TickRate;
                        Surge(m, f, 0.3f + Comeback(m, f), 6f, e);
                    }
                    break;
                case PunchEventType.HaymakerLanded:
                    if (f >= 0) Surge(m, f, 0.45f + Comeback(m, f), 10f, e);
                    Heat = MathF.Min(1f, Heat + 0.3f);
                    break;
                case PunchEventType.Stunned:
                    // The man stunned is e.Fighter: the surge is for the other.
                    if (f >= 0) Surge(m, 1 - f, 0.35f + Comeback(m, 1 - f), 8f, e);
                    break;
                case PunchEventType.Knockdown:
                    if (f >= 0) Surge(m, 1 - f, 0.85f, 20f, e);
                    Heat = 1f;
                    break;
                case PunchEventType.GetUp:
                    // They love a man who beats the count.
                    if (f >= 0) Surge(m, f, 0.4f, 8f, e);
                    Heat = MathF.Min(1f, Heat + 0.4f);
                    break;
                case PunchEventType.Foul:
                {
                    if (f < 0) break;
                    var kind = (FoulKind)(int)e.Value;
                    float weight = kind == FoulKind.Holding ? 0.4f : kind == FoulKind.Late ? 0.7f : 1f;
                    bool seen = i + 1 < ev.Count && ev[i + 1].Type == PunchEventType.FoulSeen && ev[i + 1].Fighter == f && ev[i + 1].Tick == e.Tick;
                    // They saw it, whether he did or not.
                    Anger[f] = MathF.Min(1f, Anger[f] + (seen ? 0.12f : 0.3f) * weight);
                    if (!seen) RefAnger = MathF.Min(1f, RefAnger + 0.22f * weight * (1f + 1.5f * RefAnger)); // and again: it builds
                    Base[f] = MathF.Max(Diehards, Base[f] - 0.015f * weight);
                    Heat = MathF.Min(1f, Heat + 0.2f);
                    break;
                }
                case PunchEventType.PointDeducted:
                    // A point off for holding is a soft call.
                    if ((FoulKind)(int)e.Value == FoulKind.Holding) RefAnger = MathF.Min(1f, RefAnger + 0.4f);
                    break;
                case PunchEventType.RefStoppage:
                    // Stopped while he could still fight back: the house hates it.
                    if (f >= 0 && m.Fighters[f].Health > 0.4f * m.Config.MaxHealth) RefAnger = MathF.Min(1f, RefAnger + 0.85f);
                    break;
                case PunchEventType.Showboat:
                    // His fans love it; everyone else is livid.
                    if (f < 0) break;
                    Surge(m, f, 0.12f, 3f, e, quiet: true);
                    Anger[1 - f] *= 0.8f;
                    Anger[f] = MathF.Min(1f, Anger[f] + 0.18f);
                    Heat = MathF.Min(1f, Heat + 0.25f);
                    break;
                case PunchEventType.FightEnd:
                    if (m.Result != null && m.Result.Ending == FightEnding.Decision && Robbery(m)) RefAnger = 1f;
                    break;
            }
        }

        /// <summary>A man who was being beaten, landing big: the house wants the comeback (extra strength for the surge).</summary>
        private static float Comeback(PunchMatch m, int f) =>
            (m.Fighters[1 - f].Health - m.Fighters[f].Health) > 0.25f * m.Config.MaxHealth ? 0.2f : 0f;

        /// <summary>The loser clearly did more: landed and hurt more (by a margin).</summary>
        public static bool Robbery(PunchMatch m)
        {
            int w = m.Result.Winner;
            if (w < 0) return false;
            FighterStats win = m.Fighters[w].Stats, lose = m.Fighters[1 - w].Stats;
            float dw = win.DamageDealtHead + win.DamageDealtBody, dl = lose.DamageDealtHead + lose.DamageDealtBody;
            return dl > dw * 1.2f + 10f && lose.Landed > win.Landed;
        }

        private void Surge(PunchMatch m, int side, float strength, float seconds, PunchEvent e, bool quiet = false)
        {
            strength = Math.Clamp(strength, 0f, 1f);
            if (SurgeSide == side)
            {
                if (strength > SurgeStrength) SurgeStrength = strength;
                SurgeTicks = Math.Max(SurgeTicks, (int)(seconds * m.Config.TickRate));
                return;
            }
            // A weaker moment doesn't take the house off a stronger surge for the other man.
            if (SurgeSide >= 0 && SurgeStrength > strength) return;
            if (SurgeSide >= 0) EndSurge();
            SurgeSide = side; SurgeStrength = strength; SurgeTicks = (int)(seconds * m.Config.TickRate);
            if (!quiet) { Surges++; SurgeAt = e.Tick; SurgeCause = e.Type; SurgeFrom = side; }
            Heat = MathF.Min(1f, Heat + 0.3f * strength);
        }

        /// <summary>The surge settles: most go back, about one in five converts stays.</summary>
        private void EndSurge()
        {
            for (int i = 0; i < 2; i++) Base[i] += 0.2f * (Support[i] - Base[i]);
            float total = Base[0] + Base[1];
            if (total > 0.95f) { Base[0] *= 0.95f / total; Base[1] *= 0.95f / total; }
            for (int i = 0; i < 2; i++) Base[i] = MathF.Max(Diehards, Base[i]);
            SurgeSide = -1; SurgeStrength = 0f; SurgeTicks = 0;
        }

        /// <summary>A new round: the boredom's gone (the break was a rest), and the anger has cooled a little.</summary>
        public void NewRound()
        {
            Dull = 0f; _output = 5f;
            for (int i = 0; i < 2; i++) Anger[i] *= 0.6f;
            RefAnger *= 0.7f;
        }

        /// <summary>After ReadState: the event log isn't part of the state, so start reading from where it is now.</summary>
        public void SkipTo(int events) => _seen = events;

        public void Write(BinaryWriter w)
        {
            for (int i = 0; i < 2; i++) { w.Write(Base[i]); w.Write(Support[i]); w.Write(Anger[i]); w.Write(_recent[i]); }
            w.Write(RefAnger); w.Write(Dull); w.Write(Heat); w.Write(SurgeSide); w.Write(SurgeStrength); w.Write(SurgeTicks);
            w.Write(_output); w.Write(_flurryReadyAt); w.Write(_wasTurned);
        }

        public void Read(BinaryReader r)
        {
            for (int i = 0; i < 2; i++) { Base[i] = r.ReadSingle(); Support[i] = r.ReadSingle(); Anger[i] = r.ReadSingle(); _recent[i] = r.ReadSingle(); }
            RefAnger = r.ReadSingle(); Dull = r.ReadSingle(); Heat = r.ReadSingle(); SurgeSide = Math.Clamp(r.ReadInt32(), -1, 1); SurgeStrength = r.ReadSingle(); SurgeTicks = r.ReadInt32();
            _output = r.ReadSingle(); _flurryReadyAt = r.ReadInt32(); _wasTurned = r.ReadBoolean();
        }
    }
}
