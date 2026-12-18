using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Coachbots.Punch;

namespace Coachbots.Dev
{
    /// <summary>`SimRunner punch-snap [seed] [atTick]`: save a fight mid-way, load it into a fresh match, play both on, and name the first field that differs.</summary>
    public static class SnapDebug
    {
        public static int Run(string[] args)
        {
            int seed = args.Length > 1 ? int.Parse(args[1]) : 321, at = args.Length > 2 ? int.Parse(args[2]) : 3000;
            var a = new PunchMatch(new PunchConfig(), seed, new PunchOrders { Head = HeadMove.Weave }, new PunchOrders { Focus = Focus.GoForKO });
            for (int i = 0; i < at; i++) { if (a.Phase == PunchPhase.BetweenRounds) a.StartNextRound(); a.Step(); }
            Console.WriteLine($"at tick {a.Tick}: phase {a.Phase}, round {a.Round}, over {a.IsOver}, down {a.Fighters[0].Down}/{a.Fighters[1].Down}, stunned {a.Fighters[0].Stunned}/{a.Fighters[1].Stunned}");
            var ms = new MemoryStream();
            a.WriteState(new BinaryWriter(ms));
            var b = new PunchMatch(new PunchConfig(), seed, new PunchOrders(), new PunchOrders());
            ms.Position = 0; b.ReadState(new BinaryReader(ms));
            Diff(a, b, "right after loading");
            for (int i = 0; i < 6000 && !a.IsOver; i++)
            {
                if (a.Phase == PunchPhase.BetweenRounds) { a.StartNextRound(); b.StartNextRound(); }
                a.Step(); b.Step();
                if (a.StateHash() != b.StateHash()) { Console.WriteLine($"hashes part at tick {a.Tick} ({i + 1} after the load), phase {a.Phase}"); Diff(a, b, "then"); return 1; }
            }
            Console.WriteLine("identical to the end");
            return 0;
        }

        private static void Diff(PunchMatch a, PunchMatch b, string when)
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            void Walk(object x, object y, string path, int depth)
            {
                if (x == null || y == null || depth > 3) return;
                foreach (FieldInfo f in x.GetType().GetFields(all))
                {
                    object u = f.GetValue(x), v = f.GetValue(y);
                    Type t = f.FieldType;
                    if (t.IsPrimitive || t.IsEnum || t == typeof(string)) { if (!Equals(u, v)) Console.WriteLine($"   {when}: {path}.{f.Name}: {u} vs {v}"); }
                    else if (t.IsArray && u is Array ua && v is Array va && ua.Length == va.Length && ua.Length <= 16)
                        for (int i = 0; i < ua.Length; i++)
                        {
                            object p = ua.GetValue(i), q = va.GetValue(i);
                            if (p != null && (p.GetType().IsPrimitive || p.GetType().IsEnum)) { if (!Equals(p, q)) Console.WriteLine($"   {when}: {path}.{f.Name}[{i}]: {p} vs {q}"); }
                            else Walk(p, q, $"{path}.{f.Name}[{i}]", depth + 1);
                        }
                    else if (t.Namespace == "Coachbots.Punch" && t.IsClass) Walk(u, v, path + "." + f.Name, depth + 1);
                }
            }
            Walk(a, b, "match", 0);
        }
    }
}
