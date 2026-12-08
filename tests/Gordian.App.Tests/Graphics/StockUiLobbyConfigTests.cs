// tests/Gordian.App.Tests/Graphics/StockUiLobbyConfigTests.cs
using System.Linq;
using System.Numerics;
using Gordian.App.Graphics;
using Gordian.Engine.Ui.Lobby;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// The title screen's Mog Wardrobe icons (#921) and the Config window's slider clicks (#554), without a GPU: the
    /// placements the drawing uses, against the retail client under Ashita (2026-12-08, 1920 x 1080 and 1440 x 1080).
    /// </summary>
    public class StockUiLobbyConfigTests
    {
        [Fact]
        public void WardrobeIcons_FollowTheFeatureBits()
        {
            // Bits 2 and 4: wardrobes 3 and 5 (lobbywin #227 and #229); bits 0, 1 and 8 light nothing.
            var images = StockUiLobby.WardrobeIconPlacements(0b1_0001_0111u, 1920, 1080).Select(p => p.Image).ToArray();

            Assert.Equal(new[] { 227, 229 }, images);
            Assert.Empty(StockUiLobby.WardrobeIconPlacements(null, 1920, 1080));
            Assert.Equal(6, StockUiLobby.WardrobeIconPlacements(0xFCu, 1920, 1080).Count());
        }

        [Theory]
        [InlineData(1920u, 1080u, 227f, 63f)]
        [InlineData(1440u, 1080u, 170f, 47f)]
        public void WardrobeIcons_StandWhereRetailDrawsThem(uint width, uint height, float firstLeft, float pitch)
        {
            var placements = StockUiLobby.WardrobeIconPlacements(0xFCu, width, height).ToArray();
            Vector2 first = Vector2.Transform(Vector2.Zero, placements[0].Transform);
            Vector2 second = Vector2.Transform(Vector2.Zero, placements[1].Transform);
            Vector2 bottom = Vector2.Transform(new Vector2(0, 16), placements[0].Transform);

            Assert.InRange(first.X, firstLeft - 2, firstLeft + 2);
            Assert.InRange(second.X - first.X, pitch - 1, pitch + 1);
            Assert.InRange(first.Y, 811, 815); // retail's chests from y 814, 33 px tall
            Assert.InRange(bottom.Y - first.Y, 32, 35);
        }

        [Fact]
        public void SliderFractionAt_MapsAClickAlongTheSlider()
        {
            var backend = new LobbyRenderTests.FakeBackend();
            backend.List.Add(LobbyRenderTests.Character(1, "Knot", 1, 0, 1, 1));
            var lobby = new LobbyController(backend, null, null, showLicence: false);
            foreach (var input in new[] { LobbyInput.Down, LobbyInput.Down, LobbyInput.Down, LobbyInput.Confirm }) lobby.HandleInput(input);
            var config = lobby.ConfigWindow!;
            float left = config.Definition.Frame.X + 72; // the volume slider's left end (button 1 at x 72, 192 wide)

            Assert.Equal(0f, StockUiLobby.SliderFractionAt(lobby, config, LobbyController.ConfigVolumeSlider, left));
            Assert.Equal(0.5f, StockUiLobby.SliderFractionAt(lobby, config, LobbyController.ConfigVolumeSlider, left + 96));
            Assert.Equal(1f, StockUiLobby.SliderFractionAt(lobby, config, LobbyController.ConfigVolumeSlider, left + 500));
            Assert.Null(StockUiLobby.SliderFractionAt(lobby, config, LobbyController.ConfigMusicLatest, left));
            Assert.Null(StockUiLobby.SliderFractionAt(lobby, lobby.MainMenu!, LobbyController.ConfigVolumeSlider, left));
        }
    }
}
