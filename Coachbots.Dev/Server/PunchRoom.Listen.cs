using System.Collections.Generic;
using System.Linq;
using Coachbots.Net;

namespace Coachbots.Server
{
    /// <summary>
    /// Punch! listen in (phase 11): watchers who switch it on hear both coaches' real voices, live. A coach's game sends
    /// its microphone only while the talk button is held, and only if that player hasn't opted out (Connection.ShareVoice,
    /// which starts off until their game says otherwise). Each chunk goes to the listening watchers at once and nowhere
    /// else: never to either coach, never to a watcher who isn't listening, never to disk or the log. A coach sending
    /// faster than real time has the excess dropped. Coaches are told how many are listening.
    /// </summary>
    public sealed partial class PunchRoom
    {
        private readonly HashSet<Connection> _listening = new HashSet<Connection>();
        private readonly PunchVoiceLimiter[] _voiceLimit = { new PunchVoiceLimiter(), new PunchVoiceLimiter() };

        private int ListenerCount() => _listening.Count(c => _members.Contains(c) && IsWatcher(c));

        private void SendListeners() => ToAll(PunchBetCodec.Listeners(ListenerCount()));

        public string Listen(Connection c, bool on)
        {
            lock (_lock)
            {
                if (!_members.Contains(c)) return "not in a room";
                if (!IsWatcher(c)) return "the corners can't listen in on each other";
                bool changed = on ? _listening.Add(c) : _listening.Remove(c);
                if (changed) SendListeners();
                return null;
            }
        }

        /// <summary>A coach's voice chunk: relayed to the listeners, or dropped. Never stored, never logged.</summary>
        public void Voice(Connection c, PunchVoiceChunk chunk)
        {
            lock (_lock)
            {
                int seat = SeatOf(c.User?.Id);
                if (seat < 0 || !c.ShareVoice || _state != 1 || _match == null || _phase == PunchRoomPhase.Over) return;
                if (!_voiceLimit[seat].Take(chunk.Samples, _watch.Elapsed.TotalSeconds)) return; // faster than real time
                chunk.Fighter = seat;
                byte[] msg = null;
                foreach (Connection l in _listening)
                {
                    if (!_members.Contains(l) || !IsWatcher(l)) continue;
                    msg ??= PunchVoiceCodec.VoiceOut(chunk);
                    l.Send(msg);
                }
            }
        }

        /// <summary>Under the lock, as someone leaves.</summary>
        private void Left(Connection c)
        {
            if (_listening.Remove(c) && _members.Count > 0) SendListeners();
        }
    }
}
