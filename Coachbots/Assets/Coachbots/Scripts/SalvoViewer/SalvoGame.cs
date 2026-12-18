using System.Collections.Generic;
using System.Globalization;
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
        /// <summary>A line over the field saying what drives the gunner (local play without the AI helper says so).</summary>
        public string GunnerNote = "";

        public abstract bool Online { get; }
        public abstract void Update(float now);
        public abstract void Say(string words, float now);
        public abstract void PickItem(SalvoItem item);
        public abstract void Buy(SalvoItem item);
        public abstract void SetReady(bool ready);
        /// <summary>The player is typing or talking: the volley won't fire early under them.</summary>
        public abstract void Hold(bool on);
        /// <summary>Plays the computers' remaining volleys at once (see <see cref="CanSkip"/>).</summary>
        public abstract void Skip();
        /// <summary>The player's cannon is out, and so is every other player's: nothing left but to see who wins.</summary>
        public bool CanSkip
        {
            get
            {
                if (Me < 0 || Mirror == null || Mirror.Match.RoundOver || State.Phase == SalvoRoomPhase.Shop || State.Phase == SalvoRoomPhase.Over) return false;
                IReadOnlyList<SalvoCannon> cs = Mirror.Match.Cannons;
                for (int i = 0; i < cs.Count && i < State.Players.Length; i++)
                    if (cs[i].Alive && (i == Me || (!State.Players[i].Computer && State.Players[i].Connected))) return false;
                return true;
            }
        }
        /// <summary>The mirror's event count after it last jumped ahead (a late join, a resync, a skip): nothing before it needs showing.</summary>
        public int JumpedTo { get; private set; }
        public virtual void Dispose() { }

        public int Me => State.Me;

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

        private int _toldRound, _toldTurn; // the last volley the feed has told

        /// <summary>A clean slate: a new series, or the room left behind.</summary>
        protected void Reset()
        {
            State = new SalvoStateInfo();
            Mirror = null;
            Radio.Clear(); Feed.Clear();
            JumpedTo = 0; _toldRound = 0; _toldTurn = 0;
        }

        protected void OnRound(SalvoRoundStartInfo r)
        {
            bool again = Mirror != null && Mirror.Round.Round == r.Round && Mirror.Round.Seed == r.Seed; // a resync
            Mirror = new SalvoMirror(r);
            JumpedTo = 0;
            if (again) return;
            _toldRound = r.Round; _toldTurn = 0;
            Feed.Add(new SalvoLogLine($"ROUND {r.Round}{(r.BestOf > 1 ? "  ·  BEST OF " + r.BestOf : "")}  ·  A FRESH BATTLEFIELD", -1));
            Trim(Feed);
        }

        protected void OnVolley(SalvoVolleyInfo v)
        {
            if (Mirror == null) return;
            Mirror.Push(v);
            // Someone arriving mid-round gets every volley so far at once: play all but the newest straight away.
            if (Mirror.Queued > 1 || (Mirror.Queued == 1 && Mirror.Current != null))
            {
                while (Mirror.Queued > 1 || (Mirror.Queued == 1 && Mirror.Current != null)) Mirror.Advance();
                JumpedTo = Mirror.Match.Events.Count;
            }
            if (v.Round == _toldRound && v.Turn <= _toldTurn) return; // a resync: already told
            _toldRound = v.Round; _toldTurn = v.Turn;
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
                    case SalvoDeskOutcome.Fired when v.Words[i].Length == 0:
                        Feed.Add(new SalvoLogLine($"{name}: USED A {ItemName(v.Orders[i].Item)}", i));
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
            if (r.Ok) Radio.Add(new SalvoLogLine(string.Format(CultureInfo.InvariantCulture, "GUNNER ({0:0} DEG, {1:0}%): \"{2}\"", r.Angle, r.Power, r.Reply), Me));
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

        /// <summary>An item's name on the screens.</summary>
        public static string ItemName(SalvoItem item)
        {
            switch (item)
            {
                case SalvoItem.Basic: return "SHELL";
                case SalvoItem.Heavy: return "HEAVY SHELL";
                case SalvoItem.Nuke: return "NUKE";
                case SalvoItem.Cluster: return "CLUSTER";
                case SalvoItem.DirtBall: return "DIRT BALL";
                case SalvoItem.DirtWall: return "DIRT WALL";
                case SalvoItem.RepairKit: return "REPAIR KIT";
                case SalvoItem.Digout: return "DIGOUT";
                case SalvoItem.Parachute: return "PARACHUTE";
                case SalvoItem.LightShield: return "LIGHT SHIELD";
                case SalvoItem.HeavyShield: return "HEAVY SHIELD";
                default: return item.ToString().ToUpperInvariant();
            }
        }

        /// <summary>A gunner key's title ("Cocky ace"), or the key itself for computer gunners.</summary>
        public static string GunnerTitle(string key)
        {
            foreach (SalvoGunnerPersonality p in SalvoGunners.All) if (SalvoGunners.Key(p) == key) return SalvoGunners.Title(p);
            return key ?? "";
        }
    }
}
