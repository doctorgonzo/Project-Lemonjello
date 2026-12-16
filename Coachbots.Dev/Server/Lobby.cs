using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Net;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>All rooms. A connection is in at most one room at a time.</summary>
    public sealed class Lobby
    {
        private const string IdLetters = "ABCDEFGHJKLMNPQRSTUVWXYZ"; // no I or O
        private readonly ConcurrentDictionary<string, Room> _rooms = new ConcurrentDictionary<string, Room>();
        private readonly Random _rng = new Random();
        private readonly ILogger _log;

        /// <summary>Started for tests: rooms may run faster than real time.</summary>
        public bool TestMode { get; }

        /// <summary>Turns players' words into live orders (Claude, or a fake for tests).</summary>
        public IOrderService Orders { get; }
        /// <summary>Live orders per player per hour, across all rooms.</summary>
        public OrderLimiter Limiter { get; }

        public Lobby(ILogger log, bool testMode, IOrderService orders, OrderLimiter limiter)
        {
            _log = log; TestMode = testMode; Orders = orders; Limiter = limiter;
        }

        public int RoomCount => _rooms.Count;

        public IReadOnlyList<RoomInfo> List() =>
            _rooms.Values.Select(r => r.Info()).OrderByDescending(i => i.State).ThenBy(i => i.Name).ThenBy(i => i.Id).ToList();

        /// <summary>Creates a room; its creator becomes host and takes the first seat. Returns an error or null.</summary>
        public string Create(Connection owner, RoomConfig config)
        {
            if (owner.User == null) return "sign in to create a room";
            string bad = MatchSetup.Validate(config, TestMode);
            if (bad != null) return bad;
            Leave(owner);
            Room room;
            lock (_rng)
            {
                string id;
                do id = new string(Enumerable.Range(0, 4).Select(_ => IdLetters[_rng.Next(IdLetters.Length)]).ToArray());
                while (_rooms.ContainsKey(id));
                room = new Room(id, config, this, _log);
                _rooms[id] = room;
            }
            _log.LogInformation("Room {Id} created by {User}", room.Id, owner.User.Name);
            room.Add(owner, 0);
            return null;
        }

        public bool Watch(Connection c, string id)
        {
            if (!_rooms.TryGetValue((id ?? "").ToUpperInvariant(), out Room room) || room.Closed) return false;
            if (c.Room == room) return true;
            Leave(c);
            room.Add(c);
            return true;
        }

        public void Leave(Connection c) => c.Room?.Remove(c);

        internal void Close(Room room)
        {
            if (_rooms.TryRemove(room.Id, out _)) _log.LogInformation("Room {Id} closed", room.Id);
        }
    }
}
