using System.Collections.Generic;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>
    /// A vector stroke font, like old radar and oscilloscope displays. Each glyph is a few line strokes
    /// on a 4 x 6 grid, so text glows exactly like the rest of the scene. Uppercase only.
    /// Format: points are "xy" digit pairs separated by spaces; '|' starts a new stroke.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class StrokeFont
    {
        public const float GlyphWidth = 4f;
        public const float GlyphHeight = 6f;
        public const float Advance = 6f;

        private static readonly Dictionary<char, string> Source = new Dictionary<char, string>
        {
            ['A'] = "00 04 26 44 40|03 43",
            ['B'] = "00 06 36 45 44 33 03|33 42 41 30 00",
            ['C'] = "46 16 05 01 10 40",
            ['D'] = "00 06 26 44 42 20 00",
            ['E'] = "46 06 00 40|03 33",
            ['F'] = "46 06 00|03 33",
            ['G'] = "46 16 05 01 10 40 43 23",
            ['H'] = "00 06|40 46|03 43",
            ['I'] = "16 36|26 20|10 30",
            ['J'] = "46 41 30 10 01",
            ['K'] = "00 06|46 03 40",
            ['L'] = "06 00 40",
            ['M'] = "00 06 23 46 40",
            ['N'] = "00 06 40 46",
            ['O'] = "10 01 05 16 36 45 41 30 10",
            ['P'] = "00 06 36 45 44 33 03",
            ['Q'] = "10 01 05 16 36 45 41 30 10|22 40",
            ['R'] = "00 06 36 45 44 33 03|23 40",
            ['S'] = "46 16 05 04 13 33 42 41 30 00",
            ['T'] = "06 46|26 20",
            ['U'] = "06 01 10 30 41 46",
            ['V'] = "06 20 46",
            ['W'] = "06 10 23 30 46",
            ['X'] = "06 40|00 46",
            ['Y'] = "06 23 46|23 20",
            ['Z'] = "06 46 00 40",
            ['0'] = "10 01 05 16 36 45 41 30 10|41 05",
            ['1'] = "15 26 20|10 30",
            ['2'] = "05 16 36 45 44 00 40",
            ['3'] = "05 16 36 45 44 33 13|33 42 41 30 10 01",
            ['4'] = "30 36 02 42",
            ['5'] = "46 06 04 34 43 41 30 00",
            ['6'] = "45 36 16 05 01 10 30 41 42 33 03",
            ['7'] = "06 46 20",
            ['8'] = "13 04 05 16 36 45 44 33 13 02 01 10 30 41 42 33",
            ['9'] = "01 10 30 41 45 36 16 05 04 13 43",
            ['.'] = "10 20 21 11 10",
            [','] = "21 20 10",
            [':'] = "12 22|14 24",
            [';'] = "14 24|22 11",
            ['-'] = "03 43",
            ['+'] = "03 43|25 21",
            ['%'] = "00 46|05 15|31 41",
            ['/'] = "00 46",
            ['('] = "26 15 11 20",
            [')'] = "26 35 31 20",
            ['['] = "36 16 10 30",
            [']'] = "16 36 30 10",
            ['>'] = "05 43 01",
            ['<'] = "45 03 41",
            ['°'] = "15 26 35 24 15",
            ['|'] = "20 26",
            ['!'] = "26 22|21 20",
            ['?'] = "05 16 36 45 44 23 22|21 20",
            ['_'] = "00 40",
            ['='] = "02 42|04 44",
            ['#'] = "10 16|30 36|02 42|04 44",
            ['\''] = "26 24",
            ['·'] = "13 23",
            ['Δ'] = "00 26 40 00",
            ['→'] = "03 43|34 43 32",
            ['←'] = "43 03|14 03 12",
            ['×'] = "15 31|11 35",
            ['*'] = "15 31|11 35|03 43",
            // Symbols that show up in code (for the code-changes view).
            ['{'] = "36 26 15 14 03 12 11 20 30",
            ['}'] = "16 26 35 34 43 32 31 20 10",
            ['"'] = "16 14|36 34",
            ['\\'] = "06 40",
            ['&'] = "40 04 05 16 26 35 34 01 10 30 42",
            ['^'] = "04 26 44",
            ['~'] = "03 14 32 43",
            ['@'] = "42 44 35 15 04 01 10 40|33 23 22 32",
            ['$'] = "45 15 04 13 33 42 31 01|26 20",
            ['`'] = "16 25",
        };

        private static Dictionary<char, Vector2[][]> _glyphs;

        public static Vector2[][] Glyph(char ch)
        {
            if (_glyphs == null) Build();
            if (ch >= 'a' && ch <= 'z') ch = char.ToUpperInvariant(ch);
            if (ch == '–' || ch == '—') ch = '-';
            return _glyphs.TryGetValue(ch, out Vector2[][] g) ? g : null;
        }

        /// <summary>The height text asked for at this size is really drawn at (see SdfFont.MinHeight).</summary>
        public static float Size(float height) => Mathf.Max(height, SdfFont.MinHeight);

        public static float Measure(string text, float height)
        {
            // Text is drawn with the game font now (SdfFont); layout measures it the same way.
            return SdfFont.Measure(text, height);
        }

        private static void Build()
        {
            _glyphs = new Dictionary<char, Vector2[][]>();
            foreach (KeyValuePair<char, string> kv in Source)
            {
                string[] strokes = kv.Value.Split('|');
                var list = new List<Vector2[]>();
                foreach (string stroke in strokes)
                {
                    string[] pts = stroke.Trim().Split(' ');
                    var poly = new Vector2[pts.Length];
                    for (int i = 0; i < pts.Length; i++)
                        poly[i] = new Vector2(pts[i][0] - '0', pts[i][1] - '0');
                    list.Add(poly);
                }
                _glyphs[kv.Key] = list.ToArray();
            }
        }
    }
}
