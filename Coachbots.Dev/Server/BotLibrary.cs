using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Coachbots.Api;
using Coachbots.Coach;
using Coachbots.Net;
using Coachbots.Sim;
using Microsoft.Extensions.Logging;

namespace Coachbots.Server
{
    /// <summary>One bot in a player's online library, as saved in its meta.json.</summary>
    public sealed class LibraryBot
    {
        public string Id { get; set; } = "";
        public string OwnerId { get; set; } = "";
        public string Name { get; set; } = "";
        public string BaseName { get; set; } = "";
        public int Version { get; set; }
        public string Changes { get; set; } = "";
        public ChassisType Chassis { get; set; }
        /// <summary>The library bot it was rewritten from, or "".</summary>
        public string ParentId { get; set; } = "";
        /// <summary>The sample it was rewritten from when it came straight from one, or "".</summary>
        public string ParentSample { get; set; } = "";
        public string LocalId { get; set; } = "";
        /// <summary>The note that made this version ("" for uploads).</summary>
        public string Note { get; set; } = "";
        /// <summary>Every coaching note in its line so far, oldest first (rewrites hand them to Claude).</summary>
        public List<string> Notes { get; set; } = new List<string>();
        public string BotTypeName { get; set; } = "";
        public string CodeHash { get; set; } = "";
        public DateTime Created { get; set; }

        public BotEntry Entry() => new BotEntry
        {
            Id = Id, Name = Name, BaseName = BaseName, Version = Version, Changes = Changes, Chassis = Chassis, ParentId = ParentId, LocalId = LocalId,
        };
    }

    /// <summary>
    /// Players' online bot libraries (multiplayer phase 5), kept in the server's data folder: bots/&lt;user&gt;/&lt;bot id&gt;/
    /// with bot.cs (the source), bot.dll (the sandbox-compiled assembly, rebuilt from bot.cs if missing) and meta.json.
    /// Library bots travel in rooms and matches as "lib:" + id. Each match loads a fresh copy of the assembly (the budget
    /// class in it is static, so rooms running at once must not share one); loaded assemblies are never unloaded.
    /// </summary>
    public sealed class BotLibrary
    {
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions { WriteIndented = true };
        private readonly object _lock = new object();
        private readonly string _root;
        private readonly ILogger _log;
        private readonly Dictionary<string, LibraryBot> _byId = new Dictionary<string, LibraryBot>();
        private readonly Dictionary<string, byte[]> _assemblies = new Dictionary<string, byte[]>();

        public BotLibrary(string dataDir, ILogger log)
        {
            _root = Path.Combine(dataDir, "bots");
            _log = log;
            Directory.CreateDirectory(_root);
            foreach (string meta in Directory.GetFiles(_root, "meta.json", SearchOption.AllDirectories))
            {
                try
                {
                    LibraryBot b = JsonSerializer.Deserialize<LibraryBot>(File.ReadAllText(meta), Json);
                    if (b != null && b.Id.Length > 0) _byId[b.Id] = b;
                }
                catch (Exception e) { _log.LogWarning(e, "Skipping unreadable library entry {File}", meta); }
            }
        }

        private static string UserDir(string userId)
        {
            string safe = Regex.Replace(userId ?? "", "[^A-Za-z0-9_-]", "_");
            if (safe.Length > 40) safe = safe.Substring(0, 40);
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userId ?? ""))).Substring(0, 8).ToLowerInvariant();
            return safe + "-" + hash;
        }

        private string BotDir(LibraryBot b) => Path.Combine(_root, UserDir(b.OwnerId), b.Id);

        public static string HashCode(string code) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((code ?? "").Replace("\r\n", "\n")))).ToLowerInvariant();

        /// <summary>The id without the "lib:" prefix (either form is accepted).</summary>
        public static string BareId(string id) => OnlineCoaching.IsLibrary(id) ? id.Substring(OnlineCoaching.LibraryPrefix.Length) : id ?? "";

        /// <summary>A player's bots, newest first.</summary>
        public List<BotEntry> List(string userId)
        {
            lock (_lock)
                return _byId.Values.Where(b => b.OwnerId == userId).OrderByDescending(b => b.Created).ThenByDescending(b => b.Version)
                    .Select(b => b.Entry()).ToList();
        }

        /// <summary>The player's own bot with this id ("lib:" prefix optional), or null.</summary>
        public LibraryBot Get(string userId, string id)
        {
            lock (_lock) return _byId.TryGetValue(BareId(id), out LibraryBot b) && b.OwnerId == userId ? b : null;
        }

        /// <summary>Any player's bot (for a room building its match, revealing a round); ownership is checked elsewhere.</summary>
        public LibraryBot Find(string id)
        {
            lock (_lock) return _byId.TryGetValue(BareId(id), out LibraryBot b) ? b : null;
        }

        public string Code(LibraryBot b)
        {
            try { return File.ReadAllText(Path.Combine(BotDir(b), "bot.cs")); }
            catch (IOException) { return ""; }
        }

        /// <summary>The highest version in a player's line of a base bot (a sample counts as version 1).</summary>
        public int MaxVersion(string userId, string baseName)
        {
            lock (_lock)
            {
                int max = 1;
                foreach (LibraryBot b in _byId.Values)
                    if (b.OwnerId == userId && string.Equals(b.BaseName, baseName, StringComparison.OrdinalIgnoreCase)) max = Math.Max(max, b.Version);
                return max;
            }
        }

        public LibraryBot FindByCode(string userId, string code)
        {
            string hash = HashCode(code);
            lock (_lock) return _byId.Values.Where(b => b.OwnerId == userId && b.CodeHash == hash).OrderBy(b => b.Created).FirstOrDefault();
        }

        /// <summary>Saves a new bot (already compiled) and returns it.</summary>
        public LibraryBot Add(LibraryBot b, string code, byte[] assembly)
        {
            lock (_lock)
            {
                do b.Id = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
                while (_byId.ContainsKey(b.Id));
                b.CodeHash = HashCode(code);
                if (b.Created == default) b.Created = DateTime.UtcNow;
                // Keep "newest first" strict even for saves within the same clock tick.
                DateTime newest = _byId.Values.Where(x => x.OwnerId == b.OwnerId).Select(x => x.Created).DefaultIfEmpty(DateTime.MinValue).Max();
                if (b.Created <= newest) b.Created = newest.AddTicks(1);
                string dir = BotDir(b);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "bot.cs"), code);
                File.WriteAllBytes(Path.Combine(dir, "bot.dll"), assembly);
                File.WriteAllText(Path.Combine(dir, "meta.json"), JsonSerializer.Serialize(b, Json));
                _byId[b.Id] = b;
                _assemblies[b.Id] = assembly;
                _log.LogInformation("Library: saved {Name} ({Id}) for {User}", b.Name, b.Id, b.OwnerId);
                return b;
            }
        }

        private byte[] AssemblyOf(LibraryBot b)
        {
            lock (_lock)
                if (_assemblies.TryGetValue(b.Id, out byte[] bytes)) return bytes;
            string dll = Path.Combine(BotDir(b), "bot.dll");
            byte[] asm = File.Exists(dll) ? File.ReadAllBytes(dll) : null;
            if (asm == null)
            {
                CompileResult cr = BotCompiler.Compile(Code(b));
                if (!cr.Success) throw new InvalidOperationException($"library bot {b.Id} no longer compiles: {string.Join("; ", cr.Errors)}");
                asm = cr.Assembly;
                b.BotTypeName = cr.BotTypeName;
                File.WriteAllBytes(dll, asm);
            }
            lock (_lock) _assemblies[b.Id] = asm;
            return asm;
        }

        /// <summary>A fresh robot brain for a library bot: its own loaded copy of the assembly, under the operation budget.</summary>
        public IBot CreateBot(string id)
        {
            LibraryBot b = Find(id) ?? throw new InvalidOperationException($"no library bot '{id}'");
            return LoadedBot.Load(AssemblyOf(b), b.BotTypeName).Create();
        }

        /// <summary>The chassis a bot's source declares.</summary>
        public static ChassisType ChassisOf(string code) =>
            Enum.TryParse(BotAuthor.DeclaredChassis(code), out ChassisType t) ? t : ChassisType.Standard;
    }
}
