// tests/Gordian.App.Tests/Graphics/ScreenRectTests.cs
using System.Numerics;
using Gordian.App.Graphics;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>The screen rectangles the blur aura (#82) and the shifted copies (#882) copy the scene inside.</summary>
    public class ScreenRectTests
    {
        [Fact]
        public void Pixels_GrowByThePad_ClampToTheTarget_AndFlipRows()
        {
            var rect = ScreenRect.Pixels(new Vector4(-0.5f, 0f, 0.5f, 0.5f), 1000, 800, 10f, clipYInverted: false);
            Assert.Equal((240u, 190u, 520u, 220u), rect);
            var inverted = ScreenRect.Pixels(new Vector4(-0.5f, 0f, 0.5f, 0.5f), 1000, 800, 10f, clipYInverted: true);
            Assert.Equal((240u, 390u, 520u, 220u), inverted);
            Assert.Equal((0u, 0u, 1000u, 800u), ScreenRect.Pixels(ScreenRect.FullScreen, 1000, 800, 50f, false));
            Assert.Equal(0u, ScreenRect.Pixels(new Vector4(2f, 2f, 3f, 3f), 1000, 800, 0f, false).Width);
        }

        [Fact]
        public void Include_GrowsAroundEachPoint_AndRefusesOneBehindTheEye()
        {
            var viewProjection = Matrix4x4.CreateLookAt(new Vector3(0f, 0f, 10f), Vector3.Zero, Vector3.UnitY) *
                                 Matrix4x4.CreatePerspectiveFieldOfView(1.0f, 1f, 0.1f, 100f);
            var ndc = ScreenRect.Empty;
            Assert.True(ScreenRect.Include(new Vector3(-1f, 0f, 0f), viewProjection, ref ndc));
            Assert.True(ScreenRect.Include(new Vector3(2f, 1f, 0f), viewProjection, ref ndc));
            Assert.True(ndc.X < 0f && ndc.Z > -ndc.X && ndc.Y == 0f && ndc.W > 0f);
            Assert.False(ScreenRect.Include(new Vector3(0f, 0f, 20f), viewProjection, ref ndc));
            Assert.Equal(ScreenRect.FullScreen, ScreenRect.Clamp(new Vector4(-5f, -5f, 5f, 5f)));
        }
    }
}
