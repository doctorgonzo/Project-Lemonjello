using System;
using System.Collections.Generic;
using System.IO;
using Coachbots.Api;
using Coachbots.Bots.Samples;
using Coachbots.Sim;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>One robot brain you can pick: a built-in sample or a version the AI wrote from coach notes.</summary>
    public sealed class BotRecord
    {
        public string Id;
        public string Name;
        public string Blurb;
        /// <summary>The sample this line of bots started from.</summary>
        public string BaseName;
        public int Version = 1;
        /// <summary>Id of the version this one was coached from. Null for samples.</summary>
        public string ParentId;
        public bool IsSample;
        /// <summary>Full source. Null for samples until fetched from the coach helper.</summary>
        public string Source;
        /// <summary>Every coach note in this bot's history, oldest first.</summary>
        public List<string> Notes = new List<string>();
        /// <summary>The AI's change list for the latest version.</summary>
        public string Changes;
        public Func<IBot> Make;
        public string TypeName;
        /// <summary>Why this bot isn't on disk, or null when it is. Its compiled code is kept for another try.</summary>
        public string SaveProblem;
        internal byte[] Unsaved;
    }

    /// <summary>
    /// The bots on offer. AI-written versions are saved under the player's data folder
    /// (source, compiled assembly and notes) and reloaded at startup.
    /// </summary>
    public sealed class BotLibrary
    {
        public readonly List<BotRecord> Bots = new List<BotRecord>();
        public string Folder { get; }

        [Serializable]
        private sealed class BotMeta
        {
            public string id, name, blurb, baseName, typeName, changes, parentId;
            public int version;
            public List<string> notes = new List<string>();
        }

        public BotLibrary()
        {
            Folder = Path.Combine(Application.persistentDataPath, "Bots");
            Bots.Add(new BotRecord { Id = "sample:Skirmisher", Name = "Skirmisher", BaseName = "Skirmisher", IsSample = true,
                Blurb = "Stops to shoot, leads its main-gun shots, and runs when it takes hits.", Make = () => new Skirmisher() });
            Bots.Add(new BotRecord { Id = "sample:Brawler", Name = "Brawler", BaseName = "Brawler", IsSample = true,
                Blurb = "Charges nose-first and shreds with the machine gun up close.", Make = () => new Brawler() });
            Bots.Add(new BotRecord { Id = "sample:Dart", Name = "Dart", BaseName = "Dart", IsSample = true,
                Blurb = "DART chassis: machine gun only, fast, thin armor. Circles at range, jinking, and strips armor.", Make = () => new Dart() });
            Bots.Add(new BotRecord { Id = "sample:Titan", Name = "Titan", BaseName = "Titan", IsSample = true,
                Blurb = "TITAN chassis: twin main guns, heavy armor, pricey shots. Plants and rations its energy.", Make = () => new Titan() });
            Bots.Add(new BotRecord { Id = "sample:Sniper", Name = "Sniper", BaseName = "Sniper", IsSample = true,
                Blurb = "SNIPER chassis: long radar. Shoots from a far nest by cover, hides when hit.", Make = () => new Sniper() });
            LoadSaved();
        }

        public int IndexOf(BotRecord b) => Bots.IndexOf(b);

        public BotRecord Find(string id) => id == null ? null : Bots.Find(b => b.Id == id);

        /// <summary>The version this one was coached from, or null.</summary>
        public BotRecord ParentOf(BotRecord b) => b == null ? null : Find(b.ParentId);

        /// <summary>Every version of a bot line (the sample first, then v2, v3...).</summary>
        public List<BotRecord> VersionsOf(string baseName)
        {
            var list = Bots.FindAll(b => b.BaseName == baseName);
            list.Sort((a, b) => a.IsSample != b.IsSample ? (a.IsSample ? -1 : 1) : a.Version.CompareTo(b.Version));
            return list;
        }

        /// <summary>Adds a freshly coached version and saves it. Returns the new record.</summary>
        public BotRecord AddCoached(BotRecord parent, string note, string source, string changes, byte[] dll, string typeName)
        {
            LoadedBot loaded = LoadedBot.Load(dll, typeName);
            int version = NextVersion(parent.BaseName);
            var rec = new BotRecord
            {
                Id = $"{parent.BaseName.ToLowerInvariant()}-v{version}-{DateTime.Now:yyyyMMdd-HHmmss}",
                Name = $"{parent.BaseName} v{version}",
                BaseName = parent.BaseName,
                Version = version,
                ParentId = parent.Id,
                Source = source,
                Changes = changes,
                Make = loaded.Create,
                TypeName = typeName,
            };
            rec.Notes.AddRange(parent.Notes);
            rec.Notes.Add(note ?? "");
            rec.Blurb = string.IsNullOrWhiteSpace(note) ? $"AI-written from {parent.Name}." : $"Coached: \"{Shorten(note, 110)}\"";
            Bots.Add(rec);
            Save(rec, dll);
            return rec;
        }

        private int NextVersion(string baseName)
        {
            int v = 1;
            foreach (BotRecord b in Bots) if (b.BaseName == baseName) v = Math.Max(v, b.Version);
            return v + 1;
        }

        private static string Shorten(string s, int max)
        {
            s = s.Replace('\n', ' ').Trim();
            return s.Length <= max ? s : s.Substring(0, max - 3) + "...";
        }

        /// <summary>Tries again to save a bot that couldn't be.</summary>
        public void RetrySave(BotRecord r) { if (r?.Unsaved != null) Save(r, r.Unsaved); }

        private void WriteMeta(BotRecord r, string dir)
        {
            var meta = new BotMeta { id = r.Id, name = r.Name, blurb = r.Blurb, baseName = r.BaseName, version = r.Version, typeName = r.TypeName, changes = r.Changes, parentId = r.ParentId, notes = r.Notes };
            string path = Path.Combine(dir, "meta.json"), fresh = path + ".new";
            File.WriteAllText(fresh, JsonUtility.ToJson(meta, true));
            if (File.Exists(path)) File.Replace(fresh, path, null); else File.Move(fresh, path);
        }

        /// <summary>Gives a bot a new name. Null, or what went wrong (the name then stays).</summary>
        public string Rename(BotRecord r, string name)
        {
            if (r == null || r.IsSample) return "THAT ONE CAN'T BE RENAMED";
            string old = r.Name;
            r.Name = name;
            if (r.SaveProblem != null) return null; // not on disk yet: it goes in with the next save
            try { WriteMeta(r, Path.Combine(Folder, r.Id)); return null; }
            catch (Exception e) { r.Name = old; return "COULDN'T SAVE THE NAME: " + e.Message; }
        }

        /// <summary>
        /// Takes a bot out of the library. Its files move to a "Deleted bots" folder beside the library (a bot costs an AI
        /// call, so a wrong click shouldn't be final), and versions made from it now count as made from the one before it.
        /// Null, or what went wrong (the bot then stays).
        /// </summary>
        public string Delete(BotRecord r)
        {
            if (r == null || r.IsSample) return "THAT ONE CAN'T BE DELETED";
            try
            {
                string from = Path.Combine(Folder, r.Id);
                if (Directory.Exists(from))
                {
                    string bin = Path.Combine(Application.persistentDataPath, "Deleted bots"), to = Path.Combine(bin, r.Id);
                    Directory.CreateDirectory(bin);
                    for (int n = 2; Directory.Exists(to); n++) to = Path.Combine(bin, r.Id + "-" + n);
                    Directory.Move(from, to);
                }
            }
            catch (Exception e) { return "COULDN'T DELETE IT: " + e.Message; }
            Bots.Remove(r);
            foreach (BotRecord child in Bots.FindAll(b => b.ParentId == r.Id))
            {
                child.ParentId = r.ParentId;
                if (child.SaveProblem != null) continue;
                try { WriteMeta(child, Path.Combine(Folder, child.Id)); }
                catch (Exception e) { Debug.LogWarning($"Couldn't update bot {child.Name}: {e.Message}"); }
            }
            return null;
        }

        private void Save(BotRecord r, byte[] dll)
        {
            r.SaveProblem = null;
            r.Unsaved = null;
            try
            {
                string dir = Path.Combine(Folder, r.Id);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "bot.cs"), r.Source ?? "");
                File.WriteAllBytes(Path.Combine(dir, "bot.dll"), dll);
                WriteMeta(r, dir);
            }
            catch (Exception e)
            {
                r.SaveProblem = e.Message;
                r.Unsaved = dll;
                Debug.LogWarning($"Couldn't save bot {r.Name}: {e.Message}");
            }
        }

        private void LoadSaved()
        {
            if (!Directory.Exists(Folder)) return;
            var loaded = new List<BotRecord>();
            foreach (string dir in Directory.GetDirectories(Folder))
            {
                try
                {
                    var meta = JsonUtility.FromJson<BotMeta>(File.ReadAllText(Path.Combine(dir, "meta.json")));
                    LoadedBot lb = LoadedBot.Load(File.ReadAllBytes(Path.Combine(dir, "bot.dll")), meta.typeName);
                    loaded.Add(new BotRecord
                    {
                        Id = meta.id, Name = meta.name, Blurb = meta.blurb, BaseName = meta.baseName, Version = meta.version,
                        TypeName = meta.typeName, Changes = meta.changes, Notes = meta.notes ?? new List<string>(),
                        // Bots saved before parents were recorded: assume the previous version of the same line.
                        ParentId = string.IsNullOrEmpty(meta.parentId) ? null : meta.parentId,
                        Source = File.ReadAllText(Path.Combine(dir, "bot.cs")), Make = lb.Create,
                    });
                }
                catch (Exception e) { Debug.LogWarning($"Skipped saved bot in {dir}: {e.Message}"); }
            }
            loaded.Sort((a, b) => a.BaseName != b.BaseName ? string.CompareOrdinal(a.BaseName, b.BaseName) : a.Version.CompareTo(b.Version));
            for (int i = 0; i < loaded.Count; i++)
            {
                if (loaded[i].ParentId != null) continue;
                BotRecord prev = i > 0 && loaded[i - 1].BaseName == loaded[i].BaseName ? loaded[i - 1] : null;
                loaded[i].ParentId = prev != null ? prev.Id : "sample:" + loaded[i].BaseName;
            }
            Bots.AddRange(loaded);
        }
    }
}
