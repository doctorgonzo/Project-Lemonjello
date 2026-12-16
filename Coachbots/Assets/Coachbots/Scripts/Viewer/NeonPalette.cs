using UnityEngine;

namespace Coachbots.Viewer
{
    /// <summary>Colors for the neon tactical look. Placeholders: change freely.</summary>
    public static class NeonPalette
    {
        public static readonly Color Background = new Color(0.020f, 0.027f, 0.059f, 1f);
        public static readonly Color GridMinor = new Color(0.028f, 0.042f, 0.085f, 1f);
        public static readonly Color GridMajor = new Color(0.050f, 0.075f, 0.16f, 1f);
        public static readonly Color Border = new Color(0.22f, 0.33f, 0.62f, 1f);
        public static readonly Color Cover = new Color(0.40f, 0.50f, 0.78f, 1f);
        public static readonly Color[] Teams =
        {
            new Color(0.243f, 0.949f, 1.000f, 1f), // cyan
            new Color(1.000f, 0.310f, 0.847f, 1f), // magenta
            new Color(0.714f, 1.000f, 0.231f, 1f), // lime (#B6FF3B), designer 2026-12-16
            new Color(0.910f, 0.941f, 1.000f, 1f), // ice white (#E8F0FF), designer 2026-12-16
        };
        /// <summary>Hostile drones: the red hazard color.</summary>
        public static Color Drone => Red;
        public static readonly Color Amber = new Color(1.00f, 0.706f, 0.243f, 1f);
        public static readonly Color Red = new Color(1.00f, 0.231f, 0.306f, 1f);
        public static readonly Color Dead = new Color(0.29f, 0.32f, 0.41f, 1f);
        public static readonly Color Text = new Color(0.62f, 0.70f, 0.85f, 1f);
        public static readonly Color TextDim = new Color(0.40f, 0.47f, 0.62f, 1f);
        public static readonly Color Bright = new Color(0.88f, 0.93f, 1.00f, 1f);
        public static readonly Color Spark = new Color(1.00f, 0.95f, 0.66f, 1f);
        public static readonly Color Energy = new Color(0.243f, 0.949f, 0.627f, 1f);
        public static readonly Color PanelFill = new Color(0.03f, 0.045f, 0.10f, 0.9f);

        public static Color WithAlpha(Color c, float a) { c.a = a; return c; }
        public static Color Scale(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);
    }
}
