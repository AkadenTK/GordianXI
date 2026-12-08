// src/Gordian.App/Audio/TitleMusic.cs
using System;
using Gordian.Engine.Ui.Lobby;

namespace Gordian.App.Audio
{
    /// <summary>
    /// The title music the character lobby plays (#378). The client picks it itself: no title scene or UI DAT names a
    /// sound (xi-tools <c>docs/dats/ROM_0_23.md</c>), and its lobby Config window offers the choices of
    /// <see cref="LobbyTitleMusic"/> (labels read from the retail ROM/97/36, 2026-10-20).
    /// </summary>
    /// <remarks>
    /// Track ids referenced from LandSandBoat (https://github.com/LandSandBoat/server, <c>docs/MusicIDs.txt</c>: 108 "Title
    /// Screen 1 (Original+Zilart)", 242 "Title Screen 2 (CoP)", 179 "Title Screen 3 (ToAU)", 140 "Title Screen 4 (WotG)", 58
    /// "Title Screen 5 (Seekers)", 34 "??? (New title screen?)"). Song 6, "We Are Vana'diel", is track 34, and Latest plays
    /// it too: the retail client under Ashita played 34 for both and 108 for song 1, each at once on Confirm (found with
    /// <c>ffxi audio music</c>, 2026-12-08, #554). <b>Beyond LandSandBoat:</b> its list leaves 34 unnamed.
    /// </remarks>
    public static class TitleMusic
    {
        public const int VanadielMarch = 108;
        public const int Unity = 242;
        public const int VanadielMarch4 = 179;
        public const int WingsOfTheGoddess = 140;
        public const int ANewDirection = 58;
        public const int WeAreVanadiel = 34;

        /// <summary>The title songs the window offers, oldest first.</summary>
        public static readonly int[] Tracks = [VanadielMarch, Unity, VanadielMarch4, WingsOfTheGoddess, ANewDirection, WeAreVanadiel];

        /// <summary>The track an option plays (<paramref name="random"/> picks for <see cref="LobbyTitleMusic.Random"/>).</summary>
        public static int Track(LobbyTitleMusic option, Random random)
        {
            ArgumentNullException.ThrowIfNull(random);
            return option switch
            {
                LobbyTitleMusic.VanadielMarch => VanadielMarch,
                LobbyTitleMusic.Unity => Unity,
                LobbyTitleMusic.VanadielMarch4 => VanadielMarch4,
                LobbyTitleMusic.WingsOfTheGoddess => WingsOfTheGoddess,
                LobbyTitleMusic.ANewDirection => ANewDirection,
                LobbyTitleMusic.Random => Tracks[random.Next(Tracks.Length)],
                _ => WeAreVanadiel,
            };
        }
    }
}
