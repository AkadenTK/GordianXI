// tests/Gordian.App.Tests/Graphics/GeomancyEffectsTests.cs
using System.Numerics;
using Gordian.App.Graphics;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// The frame an Indi- aura is drawn in (#813): the player's place and heading, with the player's own size taken out and
    /// the aura model's size class scale put in.
    /// </summary>
    public class GeomancyEffectsTests
    {
        [Fact]
        public void RescaledAnchor_KeepsPlaceAndHeading_AndSwapsTheSize()
        {
            var heading = Matrix4x4.CreateRotationY(0.7f);
            var player = Matrix4x4.CreateScale(1.3f) * heading * Matrix4x4.CreateTranslation(10f, -5f, 3f);

            var aura = ZoneTerrainRenderer.RescaledAnchor(player, 0.75f);

            Assert.Equal(new Vector3(10f, -5f, 3f), aura.Translation);
            var expected = Matrix4x4.CreateScale(0.75f) * heading * Matrix4x4.CreateTranslation(10f, -5f, 3f);
            Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitX, expected), Vector3.Transform(Vector3.UnitX, aura)) < 1e-4f);
            Assert.True(Vector3.Distance(Vector3.Transform(Vector3.UnitY, expected), Vector3.Transform(Vector3.UnitY, aura)) < 1e-4f);
        }

        [Fact]
        public void RescaledAnchor_OfADegenerateTransform_LeavesItAlone()
        {
            var flat = Matrix4x4.CreateScale(0f);
            Assert.Equal(flat, ZoneTerrainRenderer.RescaledAnchor(flat, 0.75f));
        }
    }
}
