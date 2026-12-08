// src/Gordian.Engine/Ui/Lobby/LobbyConfig.cs
using System;

namespace Gordian.Engine.Ui.Lobby
{
    /// <summary>
    /// The lobby Config window's Title Music choices, in the order of the window's icons (#554): the orb, songs 1-6 and
    /// the globe. Help lines ROM/97/36 rows 251-257 and 270.
    /// </summary>
    public enum LobbyTitleMusic
    {
        /// <summary>"The title song for the most recent version of the game installed" (251; the orb).</summary>
        Latest,
        /// <summary>"Vana'diel March" from the base game and Rise of the Zilart (252; song 1).</summary>
        VanadielMarch,
        /// <summary>"Unity" from Chains of Promathia (253; song 2).</summary>
        Unity,
        /// <summary>"Vana'diel March #4" from Treasures of Aht Urhgan (254; song 3).</summary>
        VanadielMarch4,
        /// <summary>"Wings of the Goddess" (255; song 4).</summary>
        WingsOfTheGoddess,
        /// <summary>"A New Direction" from Seekers of Adoulin (256; song 5).</summary>
        ANewDirection,
        /// <summary>"We Are Vana'diel" (270; song 6, the PC window only).</summary>
        WeAreVanadiel,
        /// <summary>"At random from the various title songs for each version of the game installed" (257; the globe).</summary>
        Random,
    }

    /// <summary>Where a Log Out goes (the Config window's Logout Destination, #554).</summary>
    public enum LobbyLogoutDestination
    {
        /// <summary>The title menu (ROM/97/36 row 246).</summary>
        TitleScreen,
        /// <summary>The character list (row 247).</summary>
        CharacterSelect,
    }

    /// <summary>
    /// The Config window's Background Aspect Ratio stops, in slider order from Min to Max (retail client under Ashita,
    /// 2026-12-08: the label under the slider reads 4:3, 15:9, 15:10, 16:9, 16:10, 5:4 at stops 0-5).
    /// </summary>
    public enum LobbyBackgroundAspect
    {
        /// <summary>4:3 (Min).</summary>
        Ratio4x3,
        /// <summary>15:9.</summary>
        Ratio15x9,
        /// <summary>15:10.</summary>
        Ratio15x10,
        /// <summary>16:9.</summary>
        Ratio16x9,
        /// <summary>16:10.</summary>
        Ratio16x10,
        /// <summary>5:4 (Max).</summary>
        Ratio5x4,
    }

    /// <summary>
    /// The lobby Config window's settings (#554), one set for the whole client (the App keeps them in
    /// <c>app_settings.json</c>). <see cref="BackgroundAspect"/> null means "not chosen": the title scene keeps the window's
    /// own proportions and the slider shows the nearest stop.
    /// </summary>
    public sealed record LobbyConfig
    {
        /// <summary>The slider's range (100 steps: retail's fill moves 1.92 px of its 192 per key press).</summary>
        public const int VolumeMax = 100;

        /// <summary>The Title Music choice (Latest by default).</summary>
        public LobbyTitleMusic TitleMusic { get; init; } = LobbyTitleMusic.Latest;

        /// <summary>The Title Music and Sound Effects Volume, 0-100 (one slider for both).</summary>
        public int Volume { get; init; } = VolumeMax;

        /// <summary>Where a Log Out goes (the title menu by default).</summary>
        public LobbyLogoutDestination LogoutDestination { get; init; } = LobbyLogoutDestination.TitleScreen;

        /// <summary>The chosen aspect ratio stop; null keeps the window's own shape.</summary>
        public LobbyBackgroundAspect? BackgroundAspect { get; init; }

        /// <summary>The same settings with every value in range (a hand-edited file can hold anything).</summary>
        public LobbyConfig Normalized() => this with
        {
            TitleMusic = Enum.IsDefined(TitleMusic) ? TitleMusic : LobbyTitleMusic.Latest,
            Volume = Math.Clamp(Volume, 0, VolumeMax),
            LogoutDestination = Enum.IsDefined(LogoutDestination) ? LogoutDestination : LobbyLogoutDestination.TitleScreen,
            BackgroundAspect = BackgroundAspect is { } aspect && !Enum.IsDefined(aspect) ? null : BackgroundAspect,
        };

        /// <summary>Each stop's width and height, in <see cref="LobbyBackgroundAspect"/> order.</summary>
        private static readonly (int Width, int Height)[] AspectShapes = { (4, 3), (15, 9), (15, 10), (16, 9), (16, 10), (5, 4) };

        private static (int Width, int Height) Shape(LobbyBackgroundAspect aspect) => AspectShapes[(int)aspect];

        /// <summary>Width over height of a stop.</summary>
        public static float Ratio(LobbyBackgroundAspect aspect) => Shape(aspect).Width / (float)Shape(aspect).Height;

        /// <summary>The label retail shows under the slider for a stop ("(16:9)").</summary>
        public static string Label(LobbyBackgroundAspect aspect) => $"({Shape(aspect).Width}:{Shape(aspect).Height})";

        /// <summary>The stop whose ratio is nearest <paramref name="ratio"/> (what the slider shows before one is chosen).</summary>
        public static LobbyBackgroundAspect Nearest(float ratio)
        {
            var best = LobbyBackgroundAspect.Ratio16x9;
            float bestDistance = float.MaxValue;
            foreach (LobbyBackgroundAspect aspect in Enum.GetValues<LobbyBackgroundAspect>())
            {
                float distance = MathF.Abs(Ratio(aspect) - ratio);
                if (distance < bestDistance) { best = aspect; bestDistance = distance; }
            }
            return best;
        }
    }
}
