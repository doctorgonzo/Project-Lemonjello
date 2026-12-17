using System;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Sim;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>
    /// The zone in a room's log (designer 2026-12-17, after a zone win that looked too quick): when it appears and
    /// moves, every stretch a side holds it alone (with its running total), contested stretches, and the totals at the
    /// end. Called after every tick; it only writes when something changes, so a match logs a few dozen lines at most.
    /// </summary>
    public sealed class ZoneLog
    {
        private readonly ILogger _log;
        private readonly string _room;
        private readonly Func<int, string> _sideName;
        private int _holder = -1, _since;
        private bool _contested;
        private int _events;

        public ZoneLog(ILogger log, string room, Func<int, string> sideName)
        {
            _log = log; _room = room; _sideName = sideName;
        }

        private static string At(Match m, int tick) => (tick * m.Config.Dt).ToString("0.0") + "s";

        public void Step(Match m)
        {
            for (; _events < m.Events.Count; _events++)
            {
                SimEvent e = m.Events[_events];
                if (e.Type == SimEventType.ZoneAppeared || e.Type == SimEventType.ZoneMoved)
                    _log.LogInformation("Room {Id} zone {What} at {Time} to ({X:0}, {Y:0})", _room,
                        e.Type == SimEventType.ZoneAppeared ? "appeared" : "moved", At(m, m.Tick), e.Position.X, e.Position.Y);
            }
            if (m.ZoneHolder == _holder && m.ZoneContested == _contested && !m.IsOver) return;
            Close(m);
            _holder = m.ZoneHolder;
            _contested = m.ZoneContested;
            _since = m.Tick;
            if (m.IsOver) Totals(m);
        }

        /// <summary>The stretch that just ended, if any.</summary>
        private void Close(Match m)
        {
            float secs = (m.Tick - _since) * m.Config.Dt;
            if (_holder >= 0)
                _log.LogInformation("Room {Id} zone held by {Side} from {From} to {To} ({Secs:0.0} s; {Total:0.0} of {Win:0} s in all)",
                    _room, _sideName(_holder), At(m, _since), At(m, m.Tick), secs, m.ZoneHold(_holder), m.Config.ZoneHoldToWin);
            else if (_contested)
                _log.LogInformation("Room {Id} zone contested from {From} to {To} ({Secs:0.0} s)", _room, At(m, _since), At(m, m.Tick), secs);
        }

        private void Totals(Match m)
        {
            if (m.Zone == null) return;
            var sides = m.Robots.Select(r => r.Team).Distinct().OrderBy(t => t);
            _log.LogInformation("Room {Id} zone totals: {Totals}", _room,
                string.Join(", ", sides.Select(t => $"{_sideName(t)} {m.ZoneHold(t):0.0} s")));
        }
    }
}
