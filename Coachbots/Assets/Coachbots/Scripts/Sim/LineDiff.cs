using System;
using System.Collections.Generic;

namespace Coachbots.Sim
{
    /// <summary>
    /// Line-by-line diff (longest common subsequence, common head and tail trimmed first).
    /// Used by the viewer's code-changes screen; lives here so it can be tested without Unity.
    /// </summary>
    public static class LineDiff
    {
        public enum Kind { Same, Removed, Added }

        public readonly struct Op
        {
            public readonly Kind Kind;
            /// <summary>0-based line in the old text, or -1.</summary>
            public readonly int Old;
            /// <summary>0-based line in the new text, or -1.</summary>
            public readonly int New;
            public Op(Kind kind, int oldLine, int newLine) { Kind = kind; Old = oldLine; New = newLine; }
        }

        public static string[] Lines(string s) => (s ?? "").Replace("\r", "").Replace("\t", "    ").Split('\n');

        /// <summary>Lines match when equal apart from trailing whitespace.</summary>
        public static bool Same(string x, string y) => string.Equals(x.TrimEnd(), y.TrimEnd(), StringComparison.Ordinal);

        public static List<Op> Compute(string[] a, string[] b)
        {
            var ops = new List<Op>();
            int head = 0;
            while (head < a.Length && head < b.Length && Same(a[head], b[head])) head++;
            int tail = 0;
            while (tail < a.Length - head && tail < b.Length - head && Same(a[a.Length - 1 - tail], b[b.Length - 1 - tail])) tail++;

            for (int i = 0; i < head; i++) ops.Add(new Op(Kind.Same, i, i));

            int n = a.Length - head - tail, m = b.Length - head - tail;
            var lcs = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                    lcs[i, j] = Same(a[head + i], b[head + j]) ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            int x = 0, y = 0;
            while (x < n || y < m)
            {
                if (x < n && y < m && Same(a[head + x], b[head + y])) { ops.Add(new Op(Kind.Same, head + x, head + y)); x++; y++; }
                else if (y < m && (x >= n || lcs[x, y + 1] >= lcs[x + 1, y])) { ops.Add(new Op(Kind.Added, -1, head + y)); y++; }
                else { ops.Add(new Op(Kind.Removed, head + x, -1)); x++; }
            }

            for (int i = 0; i < tail; i++) ops.Add(new Op(Kind.Same, a.Length - tail + i, b.Length - tail + i));
            return ops;
        }
    }
}
