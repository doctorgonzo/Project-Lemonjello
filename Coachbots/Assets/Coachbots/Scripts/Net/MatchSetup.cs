using System;
using System.Collections.Generic;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Sim;

namespace Coachbots.Net
{
    /// <summary>
    /// Everything needed to rebuild a match exactly: a room's settings once random picks are resolved. The server builds its
    /// match from these, and the same settings rebuild the same match anywhere (the replay checks rely on that).
    /// </summary>
    public sealed class MatchSettings
    {
        public string RoomName = "";
        /// <summary>Index into ArenaLayouts.All, or -1 for a random arena (resolved by the server).</summary>
        public int Arena = -1;
        /// <summary>0 means pick a random seed (resolved by the server).</summary>
        public int Seed;
        /// <summary>One sample bot name per robot, 2 to 4 of them. Saved/coached bots arrive in a later phase.</summary>
        public string[] Bots = { "Skirmisher", "Dart" };
        public bool Teams;
        public int Drones;
        public bool RadarThroughCover = true;
        public float RadarMoving = 0.9375f;
        public float RadarStill = 1f;
        /// <summary>Playback speed: 1 is real time. Above 1 is for tests only.</summary>
        public float Speed = 1f;

        public MatchSettings Clone()
        {
            var c = (MatchSettings)MemberwiseClone();
            c.Bots = (string[])Bots.Clone();
            return c;
        }
    }

    public static class MatchSetup
    {
        public const int MaxDrones = 6;
        public const float MaxSpeed = 100f;

        private static (string name, Func<IBot> make)[] Samples => new (string, Func<IBot>)[]
        {
            ("Brawler", () => new Brawler()), ("Skirmisher", () => new Skirmisher()), ("Dart", () => new Dart()),
            ("Titan", () => new Titan()), ("Sniper", () => new Sniper()),
        };

        public static IReadOnlyList<string> SampleNames
        {
            get { var n = new string[Samples.Length]; for (int i = 0; i < n.Length; i++) n[i] = Samples[i].name; return n; }
        }

        public static IBot MakeSample(string name)
        {
            foreach (var s in Samples) if (string.Equals(s.name, name, StringComparison.OrdinalIgnoreCase)) return s.make();
            return null;
        }

        /// <summary>Checks settings from a client. Returns null when they are fine, otherwise a short reason.</summary>
        public static string Validate(MatchSettings s)
        {
            if (s == null) return "no settings";
            if (s.Bots == null || s.Bots.Length < 2 || s.Bots.Length > 4) return "a match needs 2 to 4 robots";
            foreach (string b in s.Bots) if (MakeSample(b) == null) return $"unknown bot '{b}'";
            if (s.Teams && s.Bots.Length != 4) return "2v2 needs 4 robots";
            if (s.Drones < 0 || s.Drones > MaxDrones) return $"drones must be 0-{MaxDrones}";
            if (s.Arena < -1 || s.Arena >= ArenaLayouts.All.Count) return "unknown arena";
            if (!(s.Speed >= 1f && s.Speed <= MaxSpeed)) return "bad speed";
            if (!(s.RadarMoving > 0.1f && s.RadarMoving < 5f) || !(s.RadarStill > 0.1f && s.RadarStill < 5f)) return "bad radar range";
            if (s.RoomName != null && s.RoomName.Length > 40) return "room name too long";
            return null;
        }

        /// <summary>Copies the settings with the random arena and seed filled in.</summary>
        public static MatchSettings Resolve(MatchSettings s, Random rng)
        {
            var r = s.Clone();
            if (r.Seed == 0) r.Seed = rng.Next(1, int.MaxValue);
            if (r.Arena < 0) r.Arena = rng.Next(ArenaLayouts.All.Count);
            return r;
        }

        public static ArenaConfig Config(MatchSettings s)
        {
            var cfg = new ArenaConfig();
            ArenaLayouts.All[s.Arena].ApplyTo(cfg);
            cfg.RadarSeesThroughCover = s.RadarThroughCover;
            cfg.RadarMovingRangeMultiplier = s.RadarMoving;
            cfg.RadarStillRangeMultiplier = s.RadarStill;
            cfg.TeamMode = s.Teams;
            cfg.DroneCount = s.Drones;
            return cfg;
        }

        /// <summary>Builds the match for resolved settings (arena and seed already picked).</summary>
        public static Match Build(MatchSettings s)
        {
            if (s.Arena < 0 || s.Seed == 0) throw new ArgumentException("Resolve the settings first.");
            var bots = new IBot[s.Bots.Length];
            var names = new string[s.Bots.Length];
            for (int i = 0; i < bots.Length; i++) { bots[i] = MakeSample(s.Bots[i]); names[i] = s.Bots[i]; }
            return new Match(Config(s), s.Seed, bots, names);
        }
    }
}
