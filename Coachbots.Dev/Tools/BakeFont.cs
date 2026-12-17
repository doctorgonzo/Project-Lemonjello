// Bakes the game's text font (Chakra Petch SemiBold) into a signed-distance-field atlas the viewer loads at runtime.
// Run inside the open Unity editor (the glyph-to-texture calls are internal to Unity, so it uses reflection):
//   unity-editor-mcp script_eval  file: ../Coachbots.Dev/Tools/BakeFont.cs
// Output: Assets/Coachbots/Resources/TextFont.bytes (see SdfFont.cs for the format).
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.TextCore;
using UnityEngine.TextCore.LowLevel;
using System.Reflection;

const string FontPath = "Assets/Coachbots/Fonts/ChakraPetch-SemiBold.ttf";
const string OutPath = "Assets/Coachbots/Resources/TextFont.bytes";
const int PointSize = 64, Padding = 8, AtlasW = 1024, AtlasH = 1024;

var chars = new List<uint>();
for (uint c = 32; c <= 126; c++) chars.Add(c);
foreach (uint c in new uint[] { 0xB7, 0xD7, 0xB0, 0x2192, 0x2190, 0x2191, 0x2193, 0x2022, 0x394, 0x2013, 0x2014, 0x2026 }) chars.Add(c);

// The face-handle calls are internal to Unity, so they're reached by reflection.
const BindingFlags All = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
System.Type FE = typeof(FontEngine);
System.Type HandleType = FE.Assembly.GetType("UnityEngine.TextCore.LowLevel.FontFaceHandle");
MethodInfo Find(string name, params System.Type[] ps)
{
    foreach (MethodInfo m in FE.GetMethods(All))
    {
        if (m.Name != name) continue;
        ParameterInfo[] p = m.GetParameters();
        if (p.Length != ps.Length) continue;
        bool match = true;
        for (int i = 0; i < p.Length; i++)
        {
            System.Type t = p[i].ParameterType.IsByRef ? p[i].ParameterType.GetElementType() : p[i].ParameterType;
            if (t != ps[i]) { match = false; break; }
        }
        if (match) return m;
    }
    throw new System.Exception("no " + name);
}
FontEngine.InitializeFontEngine();
object[] la = { Path.GetFullPath(FontPath), (float)PointSize, 0, null };
var err = (FontEngineError)Find("LoadFontFace", typeof(string), typeof(float), typeof(int), HandleType).Invoke(null, la);
if (err != FontEngineError.Success) return "load failed: " + err;
object face = la[3];
FaceInfo info = (FaceInfo)Find("GetFaceInfo", HandleType).Invoke(null, new[] { face });
MethodInfo tryIndex = Find("TryGetGlyphIndex", HandleType, typeof(uint), typeof(uint));
bool TryIndex(uint c, out uint gi)
{
    object[] a = { face, c, 0u };
    bool r = (bool)tryIndex.Invoke(null, a);
    gi = (uint)a[2];
    return r;
}

var indexes = new List<uint>();
var unicodeOf = new Dictionary<uint, uint>();
var missing = new List<string>();
foreach (uint c in chars)
{
    uint gi;
    if (TryIndex(c, out gi) && gi != 0) { if (!unicodeOf.ContainsKey(gi)) { indexes.Add(gi); } unicodeOf[gi] = c; }
    else missing.Add(((int)c).ToString("X"));
}

var tex = new Texture2D(AtlasW, AtlasH, TextureFormat.Alpha8, false);
var clear = new byte[AtlasW * AtlasH];
tex.SetPixelData(clear, 0); tex.Apply();
var free = new List<GlyphRect> { new GlyphRect(0, 0, AtlasW - 1, AtlasH - 1) };
var used = new List<GlyphRect>();
Glyph[] glyphs;
object[] aa = { face, indexes, Padding, GlyphPackingMode.BestShortSideFit, free, used, GlyphRenderMode.SDFAA, tex, null };
bool ok = (bool)Find("TryAddGlyphsToTexture", HandleType, typeof(List<uint>), typeof(int), typeof(GlyphPackingMode), typeof(List<GlyphRect>), typeof(List<GlyphRect>), typeof(GlyphRenderMode), typeof(Texture2D), typeof(Glyph[])).Invoke(null, aa);
glyphs = (Glyph[])aa[8];
if (!ok) return "pack failed";
byte[] pixels = tex.GetRawTextureData();

// Every unicode that maps to a glyph (several characters can share one glyph).
var entries = new List<(uint uni, Glyph g)>();
var byIndex = new Dictionary<uint, Glyph>();
foreach (Glyph g in glyphs) if (g != null) byIndex[g.index] = g;
foreach (uint c in chars)
{
    uint gi;
    if (TryIndex(c, out gi) && byIndex.TryGetValue(gi, out Glyph g)) entries.Add((c, g));
}

using (var bw = new BinaryWriter(File.Create(OutPath)))
{
    bw.Write(new[] { (byte)'C', (byte)'B', (byte)'F', (byte)'1' });
    bw.Write(AtlasW); bw.Write(AtlasH); bw.Write(Padding);
    bw.Write(info.pointSize); bw.Write(info.capLine); bw.Write(info.ascentLine); bw.Write(info.descentLine); bw.Write(info.lineHeight);
    bw.Write(entries.Count);
    foreach (var (uni, g) in entries)
    {
        GlyphMetrics m = g.metrics; GlyphRect r = g.glyphRect;
        bw.Write((int)uni);
        bw.Write(m.horizontalAdvance); bw.Write(m.horizontalBearingX); bw.Write(m.horizontalBearingY); bw.Write(m.width); bw.Write(m.height);
        bw.Write(r.x); bw.Write(r.y); bw.Write(r.width); bw.Write(r.height);
    }
    bw.Write(pixels);
}
Find("UnloadFontFace", HandleType).Invoke(null, new[] { face });
int maxY = 0; foreach (GlyphRect r in used) maxY = Mathf.Max(maxY, r.y + r.height);
return $"baked {entries.Count} chars, atlas used to y={maxY}, cap={info.capLine} asc={info.ascentLine} desc={info.descentLine} line={info.lineHeight}, missing: {string.Join(",", missing)}";
