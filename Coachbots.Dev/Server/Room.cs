using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Coachbots.Net;
using Coachbots.Sim;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>
    /// One room and its match. The server's match is the only real one: it steps at 60 ticks a second (times the room's
    /// speed) and sends every watcher a frame every third tick, 20 a second, carrying the events since the last frame.
    /// </summary>
    public sealed class Room
    {
        public const int TicksPerFrame = 3;
        private static readonly TimeSpan KeepFinished = TimeSpan.FromSeconds(30);

        private readonly object _lock = new object();
        private readonly List<Connection> _watchers = new List<Connection>();
        private readonly Lobby _lobby;
        private readonly ILogger _log;
        private Match _match;
        private MatchStartInfo _start;
        private byte _state; // 0 waiting, 1 playing, 2 finished

        public string Id { get; }
        public MatchSettings Settings { get; }

        public Room(string id, MatchSettings resolved, Lobby lobby, ILogger log)
        {
            Id = id; Settings = resolved; _lobby = lobby; _log = log;
        }

        public RoomInfo Info() { lock (_lock) return InfoUnlocked(); }

        public void Add(Connection c)
        {
            lock (_lock)
            {
                _watchers.Add(c);
                c.Room = this;
                c.Send(Codec.RoomJoined(InfoUnlocked()));
                if (_start != null) c.Send(Codec.MatchStart(_start)); // joining mid-match: frames follow from here
            }
        }

        public void Remove(Connection c)
        {
            bool close;
            lock (_lock)
            {
                _watchers.Remove(c);
                if (c.Room == this) c.Room = null;
                close = _watchers.Count == 0 && _state != 1; // a match keeps running with nobody watching
            }
            if (close) _lobby.Close(this);
        }

        /// <summary>Starts the match. False if it already started.</summary>
        public bool Start()
        {
            lock (_lock)
            {
                if (_state != 0) return false;
                _state = 1;
                _match = MatchSetup.Build(Settings);
                var names = new string[_match.Robots.Count];
                var chassis = new Api.ChassisType[names.Length];
                var teams = new int[names.Length];
                for (int i = 0; i < names.Length; i++) { names[i] = _match.Robots[i].Name; chassis[i] = _match.Robots[i].Chassis; teams[i] = _match.Robots[i].Team; }
                _start = new MatchStartInfo { RoomId = Id, Settings = Settings, Names = names, Chassis = chassis, Teams = teams };
                BroadcastUnlocked(Codec.MatchStart(_start));
                BroadcastUnlocked(Codec.FrameMessage(Frame.Capture(_match, 0)));
            }
            _log.LogInformation("Room {Id} started: arena {Arena}, seed {Seed}", Id, Settings.Arena, Settings.Seed);
            _ = Task.Run(RunLoop);
            return true;
        }

        private async Task RunLoop()
        {
            Match m = _match;
            int sentEvents = m.Events.Count;
            double dt = m.Config.Dt;
            var clock = Stopwatch.StartNew();
            try
            {
                while (!m.IsOver)
                {
                    int due = (int)(clock.Elapsed.TotalSeconds * Settings.Speed / dt);
                    while (m.Tick < due && !m.IsOver)
                    {
                        m.Step();
                        if (m.Tick % TicksPerFrame == 0 || m.IsOver)
                        {
                            Frame f = Frame.Capture(m, sentEvents);
                            sentEvents = m.Events.Count;
                            Broadcast(Codec.FrameMessage(f));
                        }
                    }
                    await Task.Delay(4);
                }
                MatchResult r = m.Result;
                Broadcast(Codec.MatchEnd(new MatchEndInfo { Winner = r.Winner, Reason = r.Reason ?? "", Ticks = r.Ticks, StateHash = m.StateHash() }));
                _log.LogInformation("Room {Id} finished in {Seconds:0.0}s: {Reason}", Id, r.Seconds, r.Reason);
            }
            catch (Exception e)
            {
                _log.LogError(e, "Room {Id} match failed", Id);
                Broadcast(Codec.Error("the match stopped because of a server error"));
            }
            lock (_lock) _state = 2;
            await Task.Delay(KeepFinished);
            _lobby.Close(this);
        }

        private void Broadcast(byte[] msg) { lock (_lock) BroadcastUnlocked(msg); }

        private void BroadcastUnlocked(byte[] msg)
        {
            foreach (Connection c in _watchers) c.Send(msg);
        }

        private RoomInfo InfoUnlocked() => new RoomInfo
        {
            Id = Id, Name = string.IsNullOrEmpty(Settings.RoomName) ? Id : Settings.RoomName, State = _state,
            Robots = Settings.Bots.Length, Watchers = _watchers.Count, Teams = Settings.Teams, Drones = Settings.Drones,
        };
    }
}
