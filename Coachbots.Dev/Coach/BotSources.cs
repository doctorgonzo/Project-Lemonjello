using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace Coachbots.Coach
{
    /// <summary>Source files bundled into this assembly: the bot API (the AI's manual) and the sample bots.</summary>
    public static class BotSources
    {
        public static string Resource(string logicalName)
        {
            Assembly asm = typeof(BotSources).Assembly;
            using Stream s = asm.GetManifestResourceStream(logicalName) ?? throw new FileNotFoundException("Missing embedded resource " + logicalName);
            using var r = new StreamReader(s);
            return r.ReadToEnd().Replace("\r\n", "\n");
        }

        public static IEnumerable<string> ResourceNames(string prefix) =>
            typeof(BotSources).Assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(n => n);

        /// <summary>The whole bot API, file by file.</summary>
        public static string ApiReference()
        {
            var sb = new StringBuilder();
            foreach (string name in ResourceNames("Api/"))
            {
                sb.Append("// ===== ").Append(name.Substring(4)).Append(" =====\n");
                sb.Append(Resource(name)).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>
        /// A sample bot as one self-contained file (the sample base class included), ready to compile
        /// in the sandbox or hand to the AI as a starting point.
        /// </summary>
        public static string Sample(string botName) =>
            Combine(Resource("Samples/SampleBotBase.cs"), Resource($"Samples/{botName}.cs"));

        /// <summary>Joins several C# files into one, hoisting and de-duplicating their using lines.</summary>
        public static string Combine(params string[] files)
        {
            var usings = new SortedSet<string>(StringComparer.Ordinal);
            var bodies = new List<string>();
            foreach (string f in files)
            {
                var body = new StringBuilder();
                foreach (string line in f.Replace("\r\n", "\n").Split('\n'))
                {
                    string t = line.Trim();
                    if (t.StartsWith("using ", StringComparison.Ordinal) && t.EndsWith(";", StringComparison.Ordinal) && !t.Contains("(")) usings.Add(t);
                    else body.Append(line).Append('\n');
                }
                bodies.Add(body.ToString().Trim('\n'));
            }
            return string.Join("\n", usings) + "\n\n" + string.Join("\n\n", bodies) + "\n";
        }
    }
}
