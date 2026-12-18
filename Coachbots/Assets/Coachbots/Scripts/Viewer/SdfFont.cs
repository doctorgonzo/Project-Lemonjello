using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>
    /// The game's text font: Chakra Petch SemiBold baked into a signed-distance-field atlas
    /// (Resources/TextFont.bytes, made by Coachbots.Dev/Tools/BakeFont.cs). Text sizes are cap heights, like the old
    /// stroke font, and text is shown in uppercase unless the caller keeps its case (code). Loaded on first use.
    /// </summary>
    [Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
    public static partial class SdfFont
    {
        public struct GlyphInfo
        {
            public float Advance, BearingX, BearingY, Width, Height;
            public Rect Uv; // atlas rect including the distance-field padding
        }

        /// <summary>No text is drawn or measured smaller than this (world units); 0 = as asked. The arena sets it each frame
        /// from the window's size.</summary>
        public static float MinHeight;

        private static Dictionary<char, GlyphInfo> _glyphs;
        private static Texture2D _atlas;
        private static float _capHeight = 1f, _padding;

        /// <summary>The atlas texture (single channel distance field).</summary>
        public static Texture2D Atlas { get { Load(); return _atlas; } }

        /// <summary>Distance-field padding in font units (the glyph quads are this much larger on every side).</summary>
        public static float Padding { get { Load(); return _padding; } }

        public static float CapHeight { get { Load(); return _capHeight; } }

        public static bool TryGet(char ch, out GlyphInfo g, bool keepCase = false)
        {
            Load();
            if (!keepCase && ch >= 'a' && ch <= 'z') ch = char.ToUpperInvariant(ch);
            if (_glyphs.TryGetValue(ch, out g)) return true;
            return _glyphs.TryGetValue('?', out g);
        }

        /// <summary>Width of a line of text drawn at this cap height.</summary>
        public static float Measure(string text, float height, bool keepCase = false)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            Load();
            if (height < MinHeight) height = MinHeight;
            float scale = height / _capHeight, w = 0f;
            foreach (char ch in text)
                if (TryGet(ch, out GlyphInfo g, keepCase)) w += g.Advance;
            return w * scale;
        }

        private static void Load()
        {
            if (_glyphs != null && _atlas != null) return;
            var asset = Resources.Load<TextAsset>("TextFont");
            _glyphs = new Dictionary<char, GlyphInfo>();
            if (asset == null) { Debug.LogError("TextFont.bytes is missing from Resources"); _atlas = Texture2D.blackTexture; return; }
            using (var br = new BinaryReader(new MemoryStream(asset.bytes)))
            {
                br.ReadBytes(4); // "CBF1"
                int w = br.ReadInt32(), h = br.ReadInt32();
                _padding = br.ReadInt32();
                br.ReadSingle(); // point size
                _capHeight = br.ReadSingle();
                br.ReadSingle(); br.ReadSingle(); br.ReadSingle(); // ascent, descent, line height
                int n = br.ReadInt32();
                for (int i = 0; i < n; i++)
                {
                    int uni = br.ReadInt32();
                    var g = new GlyphInfo
                    {
                        Advance = br.ReadSingle(), BearingX = br.ReadSingle(), BearingY = br.ReadSingle(),
                        Width = br.ReadSingle(), Height = br.ReadSingle(),
                    };
                    int rx = br.ReadInt32(), ry = br.ReadInt32(), rw = br.ReadInt32(), rh = br.ReadInt32();
                    g.Uv = new Rect((rx - _padding) / w, (ry - _padding) / h, (rw + 2f * _padding) / w, (rh + 2f * _padding) / h);
                    if (uni <= char.MaxValue) _glyphs[(char)uni] = g;
                }
                byte[] pixels = br.ReadBytes(w * h);
                _atlas = new Texture2D(w, h, TextureFormat.Alpha8, false, true) { name = "TextFont", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                _atlas.SetPixelData(pixels, 0);
                _atlas.Apply(false, true);
            }
        }
    }
}
