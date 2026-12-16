using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Coachbots.Net;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>All rooms. A client is in at most one room at a time.</summary>
    public sealed class Lobby
    {
        private const string IdLetters = "ABCDEFGHJKLMNPQRSTUVWXYZ"; // no I or O
        private readonly ConcurrentDictionary<string, Room> _rooms = new ConcurrentDictionary<string, Room>();
        private readonly Random _rng = new Random();
        private readonly ILogger _log;

        public Lobby(ILogger log) { _log = log; }

        public int RoomCount => _rooms.Count;

        public IReadOnlyList<RoomInfo> List() => _rooms.Values.Select(r => r.Info()).OrderBy(i => i.State).ThenBy(i => i.Id).ToList();

        public Room Create(Connection owner, MatchSettings settings)
        {
            Leave(owner);
            Room room;
            lock (_rng)
            {
                string id;
                do id = new string(Enumerable.Range(0, 4).Select(_ => IdLetters[_rng.Next(IdLetters.Length)]).ToArray());
                while (_rooms.ContainsKey(id));
                room = new Room(id, MatchSetup.Resolve(settings, _rng), this, _log);
                _rooms[id] = room;
            }
            _log.LogInformation("Room {Id} created by client {Client}: {Bots}", room.Id, owner.Id, string.Join(", ", settings.Bots));
            room.Add(owner);
            return room;
        }

        public bool Watch(Connection c, string id)
        {
            if (!_rooms.TryGetValue(id.ToUpperInvariant(), out Room room)) return false;
            if (c.Room == room) return true;
            Leave(c);
            room.Add(c);
            return true;
        }

        public void Leave(Connection c)
        {
            Room room = c.Room;
            if (room == null) return;
            room.Remove(c);
        }

        /// <summary>Called by a room when it is empty and not playing, or long finished.</summary>
        internal void Close(Room room)
        {
            if (_rooms.TryRemove(room.Id, out _)) _log.LogInformation("Room {Id} closed", room.Id);
        }
    }
}
