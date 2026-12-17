using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Salvo;

namespace Coachbots.SalvoViewer
{
    /// <summary>One line in the radio log or the volley feed.</summary>
    public struct SalvoLogLine
    {
        public string Text;
        public int Cannon;   // whose colour it takes; -1 = neutral
        public bool Dim;
        public SalvoLogLine(string text, int cannon, bool dim = false) { Text = text; Cannon = cannon; Dim = dim; }
    }

    /// <summary>
    /// What the SALVO screens draw from, the same for a local game and an online room: the panel state (phase, clock,
    /// money, the player's own aim and pick), the mirror replaying the round, and the radio and volley logs. A local
    /// game builds these messages itself the way the server does, so both paths draw through one screen.
    /// </summary>
    public abstract class SalvoGame
    {
        public SalvoStateInfo State { get; protected set; } = new SalvoStateInfo();
        public SalvoMirror Mirror { get; private set; }
        /// <summary>The player's own gunner talk: their words and the replies.</summary>
        public readonly List<SalvoLogLine> Radio = new List<SalvoLogLine>();
        /// <summary>Gunner answers received so far (the radio list is trimmed, so the screens count these for the radio blip).</summary>
        public int RadioReplies { get; private set; }
        /// <summary>What everyone said and did, revealed after each volley.</summary>
        public readonly List<SalvoLogLine> Feed = new List<SalvoLogLine>();
        /// <summary>A short note for the player (refusals, errors), with the time it was set.</summary>
        public string Note { get; private set; } = "";
        public float NoteAt { get; private set; } = -100f;
        /// <summary>A line under the title saying what drives the gunner (local play without the AI helper says so).</summary>
        public string GunnerNote = "";

        public abstract bool Online { get; }
        public abstract void Update(float now);
        public abstract void Say(string words, float now);
        public abstract void PickItem(SalvoItem item);
        public abstract void Buy(SalvoItem item);
        public abstract void SetReady(bool ready);
        public virtual void Dispose() { }

        public int Me => State.Me;
        public bool Playing => State.Phase == SalvoRoomPhase.Clock || State.Phase == SalvoRoomPhase.Grace || State.Phase == SalvoRoomPhase.Flying;

        /// <summary>My cannon is standing and the clock is running: words go to the gunner.</summary>
        public bool CanSpeak
        {
            get
            {
                if (State.Phase != SalvoRoomPhase.Clock || Me < 0 || Mirror == null || Me >= Mirror.Match.Cannons.Count) return false;
                return Mirror.Match.Cannons[Me].Alive;
            }
        }

        public void SetNote(string text, float now) { Note = (text ?? "").ToUpperInvariant(); NoteAt = now; }

        protected void OnRound(SalvoRoundStartInfo r)
        {
            Mirror = new SalvoMirror(r);
            Feed.Add(new SalvoLogLine($"ROUND {r.Round} OF {(r.BestOf > 1 ? "BEST OF " + r.BestOf : "1")}  ·  A FRESH BATTLEFIELD", -1));
            Trim(Feed);
        }

        protected void OnVolley(SalvoVolleyInfo v)
        {
            if (Mirror == null) return;
            Mirror.Push(v);
            // Someone arriving mid-round gets every volley so far at once: play all but the newest straight away.
            while (Mirror.Queued > 1 || (Mirror.Queued == 1 && Mirror.Current != null)) Mirror.Advance();
            IReadOnlyList<SalvoCannon> cs = Mirror.Match.Cannons;
            for (int i = 0; i < v.Orders.Length && i < cs.Count; i++)
            {
                string name = cs[i].Name;
                byte o = v.Outcomes[i];
                if (o == SalvoOutcomes.Computer) continue;
                switch ((SalvoDeskOutcome)o)
                {
                    case SalvoDeskOutcome.Silent:
                        if (cs[i].Alive || v.Words[i].Length > 0) Feed.Add(new SalvoLogLine($"{name}: SILENT  ·  NO SHOT", i, true));
                        break;
                    case SalvoDeskOutcome.Late:
                        Feed.Add(new SalvoLogLine($"{name}: \"{v.Words[i]}\"  ·  THE GUNNER WAS TOO LATE", i, true));
                        break;
                    case SalvoDeskOutcome.Failed:
                        Feed.Add(new SalvoLogLine($"{name}: \"{v.Words[i]}\"  ·  THE RADIO FAILED", i, true));
                        break;
                    default:
                        Feed.Add(new SalvoLogLine($"{name}: \"{v.Words[i]}\"", i));
                        if (v.Replies[i].Length > 0) Feed.Add(new SalvoLogLine($"   GUNNER: \"{v.Replies[i]}\"", i, true));
                        break;
                }
            }
            Trim(Feed);
        }

        protected void OnRadio(SalvoRadioInfo r)
        {
            RadioReplies++;
            if (r.Ok) Radio.Add(new SalvoLogLine($"GUNNER: \"{r.Reply}\"  ({r.Angle:0} DEG  ·  {r.Power:0}%)", Me));
            else Radio.Add(new SalvoLogLine("GUNNER: " + (r.Error.Length > 0 ? r.Error : "no answer").ToUpperInvariant(), Me, true));
            Trim(Radio);
        }

        protected void LogMyWords(string words)
        {
            Radio.Add(new SalvoLogLine("YOU: \"" + words + "\"", -1));
            Trim(Radio);
        }

        private static void Trim(List<SalvoLogLine> list)
        {
            while (list.Count > 40) list.RemoveAt(0);
        }

        /// <summary>A gunner key's title ("Cocky ace"), or the key itself for computer gunners.</summary>
        public static string GunnerTitle(string key)
        {
            foreach (SalvoGunnerPersonality p in SalvoGunners.All) if (SalvoGunners.Key(p) == key) return SalvoGunners.Title(p);
            return key ?? "";
        }
    }
}
