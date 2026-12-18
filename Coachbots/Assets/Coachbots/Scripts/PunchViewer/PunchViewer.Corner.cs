using System.Collections.Generic;
using System.Text;
using Coachbots.Audio;
using Coachbots.Punch;
using Coachbots.PunchWire;
using Coachbots.Viewer;
using UnityEngine;

namespace Coachbots.PunchViewer
{
    /// <summary>
    /// The corner between rounds (phase 6). Both fighters walk to their stools; the camera leans in through the ropes at
    /// yours. It reports how it is (PunchCorner.Report, from the real numbers), then you talk strategy by voice: each
    /// thing you say goes to the AI as the boxer on the stool (op "punch-break"), which sets the next round's plan and
    /// answers in its own words, spoken through the 8-bit voice from the phonemes it writes. The bell waits for the last
    /// word; what you agreed rides into the next round's messages.
    /// </summary>
    public sealed partial class PunchViewer
    {
        private const float WalkToStool = 2.2f;

        private readonly List<CornerTurn> _talk = new List<CornerTurn>();
        private readonly List<CornerTurn> _shown = new List<CornerTurn>();
        private List<CornerLine> _report = new List<CornerLine>();
        private readonly Queue<(string text, AudioClip clip)> _sayQueue = new Queue<(string, AudioClip)>();
        private readonly List<AudioClip> _madeClips = new List<AudioClip>();
        private float _sayNextAt;
        private bool _inCorner, _breakSkipped;
        private string _cornerNote, _breakRequest;
        private PunchOrders _breakBasis;
        private bool _breakKeywords;
        private PunchReply _breakKeywordReply;

        private bool InBreak => _screen == Screen.Fight && !_match.IsOver && _introLeft <= 0f && (_match.Phase == PunchPhase.BetweenRounds || _preFightLeft > 0f);
        private bool PreFight => _preFightLeft > 0f;

        private void UpdateCorner()
        {
            if (_spectating) return; // nobody's corner: the book instead
            if (InBreak && !_inCorner) StartCorner();
            else if (!InBreak && _inCorner) EndCorner();
            if (!_inCorner) return;

            // The fighter's lines, one after another, never over each other.
            if (_sayQueue.Count > 0 && Time.unscaledTime >= _sayNextAt && (_voiceOut == null || !_voiceOut.isPlaying))
            {
                (string text, AudioClip clip) = _sayQueue.Dequeue();
                if (text != null) _shown.Add(new CornerTurn { Coach = false, Text = text });
                float length = 1f;
                if (clip != null && _voiceOut != null)
                {
                    _voiceOut.Stop();
                    _voiceOut.clip = clip;
                    _voiceOut.pitch = Random.Range(0.96f, 1.03f);
                    _voiceOut.volume = VoiceGain(0.9f);
                    _voiceOut.Play();
                    length = clip.length / _voiceOut.pitch;
                }
                _sayNextAt = Time.unscaledTime + length + 0.2f;
            }

            // The bell waits while the coach is talking or the fighter is answering (unless Enter cut the break short).
            bool busy = _voiceHeld || _voiceFinishing || _aiThinking || _sayQueue.Count > 0 || (_voiceOut != null && _voiceOut.isPlaying);
            if (busy && !_breakSkipped) { if (PreFight) _preFightLeft = Mathf.Max(_preFightLeft, 1.5f); else _breakLeft = Mathf.Max(_breakLeft, 1.5f); }
        }

        private void StartCorner()
        {
            _inCorner = true;
            _breakSkipped = false;
            _talk.Clear();
            _shown.Clear();
            _sayQueue.Clear();
            float ring = _match.Config.RingSize;
            for (int i = 0; i < 2; i++)
            {
                _rigs[i].Seat = WireRig.CornerSeat(i, ring, out V3 facing);
                _rigs[i].SeatFacing = facing;
            }
            _scene.Corner = true;
            _report = PreFight ? new List<CornerLine> { PreFightLine() } : PunchCorner.Report(_match, _me, _match.Round);
            foreach (CornerLine l in _report) _sayQueue.Enqueue((l.Text, Render(l.Phonemes, l.Text.GetHashCode())));
            _sayNextAt = Time.unscaledTime + WalkToStool;
        }

        private void EndCorner()
        {
            _inCorner = false;
            if (!_match.IsOver)
            {
                PunchFighter me = _match.Fighters[_me];
                _cornerNote = PunchCorner.AgreedNote(_talk, me.PendingOrders ?? me.Orders);
            }
            foreach (WireRig r in _rigs) r.Seat = null;
            _scene.Corner = false;
            _sayQueue.Clear();
            if (_voiceOut != null && _voiceOut.isPlaying && _voiceOut.clip != null && _madeClips.Contains(_voiceOut.clip)) _voiceOut.Stop();
        }

        /// <summary>Enter during the break: the bell rings now, even mid-sentence.</summary>
        private void SkipBreak()
        {
            if (Online) { if (!_watching) _online.SetReady(true); return; }
            _breakSkipped = true;
            _breakLeft = Mathf.Min(_breakLeft, 0.01f);
            if (PreFight) _preFightLeft = 0.01f;
        }

        /// <summary>What your fighter says before the first bell: what it's heard about this one.</summary>
        private CornerLine PreFightLine() =>
            !string.IsNullOrEmpty(_opponent.PreFight.Text) ? _opponent.PreFight
                : new CornerLine { Text = "Never seen this guy. Let's find out what he's got.", Phonemes = "N EH1 V ER _ S IY1 N _ DH IH S _ G AY1 _ _ L EH T S _ F AY1 N D _ AW1 T _ W AH T _ HH IY Z _ G AA1 T" };

        /// <summary>A line of phonemes in the fighter's 8-bit voice (null if nothing in it can be said).</summary>
        private AudioClip Render(string phonemes, int seed)
        {
            string ph = Speech.Clean(phonemes);
            if (ph == null) return null;
            float[] crunched = Grunge(Speech.Say(ph, false, seed, 82f, VoiceSpeed), seed);
            AudioClip clip = AudioClip.Create("punch-say", crunched.Length, 1, Speech.Rate, false);
            clip.SetData(crunched, 0);
            _madeClips.Add(clip);
            // Keep a handful; the oldest is long finished.
            while (_madeClips.Count > 12)
            {
                AudioClip old = _madeClips[0];
                _madeClips.RemoveAt(0);
                if (_voiceOut == null || _voiceOut.clip != old) Destroy(old);
            }
            return clip;
        }

        // ------------------------------------------------------------ the talk

        /// <summary>What the coach said on the stool: heard, read at once by the keywords, then answered by the AI.</summary>
        private void CornerTalk(string words)
        {
            PunchFighter me = _match.Fighters[_me];
            PunchOrders now = me.PendingOrders ?? me.Orders;
            _breakBasis = now.Next();
            string message = PunchCorner.DescribeBreak(_match, _me, _report, _talk, words);
            var said = new CornerTurn { Coach = true, Text = words.Trim() };
            _talk.Add(said);
            _shown.Add(said);

            PunchOrders kw = PunchVoice.Keywords(words, now, out PunchReply reply, out bool understood);
            _breakKeywords = understood;
            _breakKeywordReply = reply;
            if (understood && _match.GiveOrders(_me, kw, out _)) _cardFlash = 1f;

            _breakRequest = null;
            if (_aiReady)
            {
                _aiThinking = true;
                string id = null;
                id = _link.Send(new CoachHostRequest { op = "punch-break", note = message }, r => BreakAnswered(id, r));
                _breakRequest = id;
            }
            else FighterSays(understood ? StoolReply(kw, reply) : PunchReply.SayAgain);
        }

        private void BreakAnswered(string id, CoachHostReply r)
        {
            if (id != _breakRequest) return; // the coach has said something newer
            _breakRequest = null;
            _aiThinking = false;
            if (_match.IsOver) return;
            if (r == null || !r.ok)
            {
                if (r != null && !string.IsNullOrEmpty(r.error)) Debug.LogWarning("[Punch!] stool AI: " + r.error);
                if (InBreak) FighterSays(_breakKeywords ? StoolReply(_match.Fighters[_me].Orders, _breakKeywordReply) : PunchReply.SayAgain);
                return;
            }
            PunchOrders ai = PunchVoice.FromWire(_breakBasis ?? _match.Fighters[_me].Orders, r.guard, r.aggression, r.punchTarget, r.range, r.tempo, r.focus, r.getUpAt, r.headMove, r.dirty, r.foul, r.complain, r.showboat, r.combo, r.pattern);
            if (!InBreak)
            {
                // The bell beat him to it. Right behind an order just given it still goes in; otherwise it's too late,
                // and it mustn't use up the coach's next shout.
                _match.RefineOrders(_me, ai);
                return;
            }
            if (_match.GiveOrders(_me, ai, out _)) _cardFlash = 1f;
            string say = string.IsNullOrWhiteSpace(r.say) ? PunchVoice.ReplyText(PunchReply.GotIt) : r.say.Trim();
            if (say.Length > 120) say = say.Substring(0, 120);
            AudioClip clip = Render(r.sayPhonemes, say.GetHashCode());
            if (clip == null) _clips.TryGetValue(PunchReply.GotIt, out clip);
            _talk.Add(new CornerTurn { Coach = false, Text = say });
            _sayQueue.Enqueue((say, clip));
        }

        /// <summary>On the stool he's honest too: what his body won't let him do comes before "got it".</summary>
        private PunchReply StoolReply(PunchOrders plan, PunchReply reply) => PunchVoice.Limit(plan, _match.Fighters[_me], _match.Config) ?? reply;

        private void FighterSays(PunchReply r)
        {
            string text = PunchVoice.ReplyText(r);
            _clips.TryGetValue(r, out AudioClip clip);
            _talk.Add(new CornerTurn { Coach = false, Text = text });
            _sayQueue.Enqueue((text, clip));
        }

        // ------------------------------------------------------------ drawing

        private void DrawCorner()
        {
            int round = _match.Round;
            float halfW = HalfW;

            // Under the clock: how the round went, and the bell.
            string judged = "";
            if (PreFight)
            {
                _canvas.Text($"BEFORE THE BELL  ·  {_opponent.Name}" + (_opponent.Nickname.Length > 0 ? $" \"{_opponent.Nickname}\"" : ""), new Vector2(0f, 404f), 13f, NeonPalette.Bright, TextAlign.Center, 0.4f);
                _canvas.Text($"ROUND 1 IN {Mathf.CeilToInt(_preFightLeft)}", new Vector2(0f, 374f), 16f, _preFightLeft <= 5f ? NeonPalette.Red : NeonPalette.Amber, TextAlign.Center, 0.5f);
                DrawTalk(new Vector2(-halfW + 40f, -280f), new Vector2(-halfW + 600f, 330f));
                DrawScouting(new Vector2(halfW - 520f, 140f), new Vector2(halfW - 40f, 330f));
                return;
            }
            if (_match.RoundScores.Count >= round)
            {
                int[] card = _match.RoundScores[round - 1];
                judged = $"  ·  JUDGES {card[0]}-{card[1]}  ·  " + (card[0] == card[1] ? "EVEN ROUND" : Coaching ? (card[_me] > card[1 - _me] ? "YOUR ROUND" : "HIS ROUND") : _match.Fighters[card[0] > card[1] ? 0 : 1].Name + "'S ROUND");
            }
            _canvas.Text($"END OF ROUND {round}{judged}", new Vector2(0f, 404f), 13f, NeonPalette.Bright, TextAlign.Center, 0.4f);
            _canvas.Text($"ROUND {round + 1} IN {Mathf.CeilToInt(_breakLeft)}", new Vector2(0f, 374f), 16f, _breakLeft <= 5f ? NeonPalette.Red : NeonPalette.Amber, TextAlign.Center, 0.5f);

            DrawTalk(new Vector2(-halfW + 40f, -280f), new Vector2(-halfW + 600f, 330f));
            DrawRoundPanel(new Vector2(halfW - 520f, 20f), new Vector2(halfW - 40f, 330f), round);
        }

        /// <summary>The conversation, newest at the bottom, wrapped to the panel.</summary>
        private void DrawTalk(Vector2 min, Vector2 max)
        {
            Panel(min, max);
            _canvas.Text("IN THE CORNER", new Vector2(min.x + 24f, max.y - 34f), 13f, NeonPalette.Teams[_me], TextAlign.Left, 0.4f);
            float width = max.x - min.x - 48f;
            const float size = 12f;
            float line = Row(19f);
            var rows = new List<(string text, Color colour, bool label)>();
            foreach (CornerTurn t in _shown)
            {
                rows.Add((t.Coach ? "COACH" : "FIGHTER", t.Coach ? NeonPalette.TextDim : NeonPalette.Teams[_me], true));
                foreach (string w in Wrap(t.Coach ? t.Text.ToUpperInvariant() : t.Text.ToUpperInvariant(), size, width))
                    rows.Add((w, t.Coach ? NeonPalette.Text : NeonPalette.Bright, false));
            }
            if (_aiThinking) rows.Add(("· · ·", NeonPalette.TextDim, false));
            if (rows.Count == 0) rows.Add(((_rigs[_me].Seated ? "" : "WALKING BACK TO THE STOOL..."), NeonPalette.TextDim, false));
            float top = max.y - 70f, bottom = min.y + 24f;
            int fits = Mathf.Max(1, (int)((top - bottom) / line));
            int from = Mathf.Max(0, rows.Count - fits);
            float y = top;
            for (int i = from; i < rows.Count; i++)
            {
                (string text, Color colour, bool label) = rows[i];
                if (label) y -= 6f;
                _canvas.Text(text, new Vector2(min.x + 24f, y), label ? 9f : size, colour, TextAlign.Left, label ? 0f : 0.15f);
                y -= line;
            }
        }

        /// <summary>The round in numbers, both fighters side by side.</summary>
        private void DrawRoundPanel(Vector2 min, Vector2 max, int round)
        {
            Panel(min, max);
            FighterLine[] lines = PunchReport.Lines(_match.Events, round);
            float lx = min.x + 24f, ax = max.x - 190f, bx = max.x - 70f, y = max.y - 34f;
            _canvas.Text($"ROUND {round}", new Vector2(lx, y), 13f, NeonPalette.Bright, TextAlign.Left, 0.4f);
            _canvas.Text(_match.Fighters[0].Name, new Vector2(ax, y), 11f, NeonPalette.Teams[0], TextAlign.Center, 0.3f);
            _canvas.Text(_match.Fighters[1].Name, new Vector2(bx, y), 11f, NeonPalette.Teams[1], TextAlign.Center, 0.3f);
            (string k, string a, string b)[] rows =
            {
                ("LANDED", $"{lines[0].Landed}/{lines[0].Thrown}", $"{lines[1].Landed}/{lines[1].Thrown}"),
                ("HEAD · BODY", $"{lines[0].HeadLanded} · {lines[0].BodyLanded}", $"{lines[1].HeadLanded} · {lines[1].BodyLanded}"),
                ("DAMAGE", lines[0].Damage.ToString("0"), lines[1].Damage.ToString("0")),
                ("COUNTERS", lines[0].Counters.ToString(), lines[1].Counters.ToString()),
                ("PARRIES · WEAVES", $"{lines[0].Parried} · {lines[0].Weaved}", $"{lines[1].Parried} · {lines[1].Weaved}"),
                ("HAYMAKERS LANDED", $"{lines[0].HaymakersLanded}/{lines[0].Haymakers}", $"{lines[1].HaymakersLanded}/{lines[1].Haymakers}"),
                ("STUNNED HIM", lines[0].StunsScored.ToString(), lines[1].StunsScored.ToString()),
                ("KNOCKDOWNS", lines[0].KnockdownsScored.ToString(), lines[1].KnockdownsScored.ToString()),
                ("FOULS · REF SAW", $"{lines[0].Fouls} · {lines[0].FoulsSeen}", $"{lines[1].Fouls} · {lines[1].FoulsSeen}"),
            };
            y -= 36f;
            foreach (var (k, a, b) in rows)
            {
                _canvas.Text(k, new Vector2(lx, y), 10f, NeonPalette.TextDim, TextAlign.Left, 0f);
                _canvas.Text(a, new Vector2(ax, y), 11f, NeonPalette.Bright, TextAlign.Center, 0.1f);
                _canvas.Text(b, new Vector2(bx, y), 11f, NeonPalette.Bright, TextAlign.Center, 0.1f);
                y -= 19f;
            }
            if (PunchReport.BiggestShot(_match.Events, round, out PunchEvent big))
                _canvas.Text($"BIGGEST SHOT: {Possessive(_match.Fighters[big.Fighter].Name)} {PunchReport.PunchName(big.Punch)}", new Vector2(lx, y - 6f), 10f, NeonPalette.Amber, TextAlign.Left, 0.3f);
            string hurt = PunchReport.Injuries(_match.Fighters[_me]);
            bool none = PunchReport.Injuries(new PunchFighter(0, "", _match.Config, new PunchOrders())) == hurt;
            if (hurt.Length > 0) _canvas.Text(hurt, new Vector2(lx, y - 30f), 9f, none ? NeonPalette.TextDim : NeonPalette.Red, TextAlign.Left, 0.2f);
        }

        /// <summary>"YOUR" for the player's fighter (named YOU), "RIVAL'S" for the rest.</summary>
        private static string Possessive(string name) => name == "YOU" ? "YOUR" : name + "'S";

        /// <summary>Between lines of text: this far, or further where small text has been drawn bigger to be readable.</summary>
        private static float Row(float step) => Mathf.Max(step, SdfFont.MinHeight * 1.5f);

        /// <summary>Text over as many lines as it takes, the first at <paramref name="at"/>.</summary>
        private void Wrapped(string text, Vector2 at, float size, float width, float step, Color colour, TextAlign align)
        {
            foreach (string line in Wrap(text, size, width)) { _canvas.Text(line, at, size, colour, align, 0.05f); at.y -= Row(step); }
        }

        /// <summary>Splits text into lines no wider than <paramref name="width"/> at <paramref name="size"/>.</summary>
        private static List<string> Wrap(string text, float size, float width)
        {
            var lines = new List<string>();
            var cur = new StringBuilder();
            foreach (string word in text.Split(' '))
            {
                if (word.Length == 0) continue;
                string tryLine = cur.Length == 0 ? word : cur + " " + word;
                if (cur.Length > 0 && SdfFont.Measure(tryLine, size) > width) { lines.Add(cur.ToString()); cur.Clear(); cur.Append(word); }
                else { cur.Clear(); cur.Append(tryLine); }
            }
            if (cur.Length > 0) lines.Add(cur.ToString());
            return lines;
        }
    }
}
