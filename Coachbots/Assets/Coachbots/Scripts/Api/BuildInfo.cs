namespace Coachbots
{
    /// <summary>
    /// The game's version, shown small on the title screens. It always starts 69420 (designer's call); the number after
    /// the dot is the Punch! phase the build carries, bumped when a phase lands.
    /// </summary>
    public static class BuildInfo
    {
        public const int Major = 69420;
        public const int Minor = 13;
        public static string Version => $"{Major}.{Minor}";
        public static string Label => "V" + Version;
    }
}
