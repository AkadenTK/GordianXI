// tests/Gordian.App.Tests/Graphics/ShiftedCopyBoundsTests.cs
using System;
using System.Numerics;
using Gordian.App.Graphics;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// A shifted copy (#882) copies only the screen its quad covers: the unit quad's NDC rectangle under its world
    /// transform, or the whole screen when the quad reaches behind the eye.
    /// </summary>
    public class ShiftedCopyBoundsTests
    {
        private static readonly Matrix4x4 ViewProjection =
            Matrix4x4.CreateLookAt(new Vector3(0f, 0f, 10f), Vector3.Zero, Vector3.UnitY) *
            Matrix4x4.CreatePerspectiveFieldOfView(1.0f, 1f, 0.1f, 100f);

        [Fact]
        public void QuadBounds_AreTheQuadsCornersProjected()
        {
            // A 1-yalm half-size quad 10 yalms ahead: +-1 / (10 tan 0.5) = +-0.183 in NDC on both axes.
            var bounds = ZoneTerrainRenderer.QuadScreenBounds(Matrix4x4.Identity, ViewProjection);
            float expected = 1f / (10f * MathF.Tan(0.5f));
            Assert.Equal(-expected, bounds.X, 3);
            Assert.Equal(-expected, bounds.Y, 3);
            Assert.Equal(expected, bounds.Z, 3);
            Assert.Equal(expected, bounds.W, 3);

            // Scaled up and moved right, the rectangle grows and follows it.
            var moved = ZoneTerrainRenderer.QuadScreenBounds(Matrix4x4.CreateScale(2f) * Matrix4x4.CreateTranslation(3f, 0f, 0f), ViewProjection);
            Assert.Equal(expected, moved.X, 3);
            Assert.Equal(5f * expected, moved.Z, 3);
        }

        [Fact]
        public void QuadBehindTheEye_CoversTheWholeScreen()
        {
            var behind = ZoneTerrainRenderer.QuadScreenBounds(Matrix4x4.CreateTranslation(0f, 0f, 20f), ViewProjection);
            Assert.Equal(new Vector4(-1f, -1f, 1f, 1f), behind);
        }
    }
}
