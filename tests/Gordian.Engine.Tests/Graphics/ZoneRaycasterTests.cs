// tests/Gordian.Engine.Tests/Graphics/ZoneRaycasterTests.cs
using System.Numerics;
using Gordian.Engine.Graphics;
using Gordian.Core.Resources.Models;
using Xunit;

namespace Gordian.Engine.Tests.Graphics
{
    public class ZoneRaycasterTests
    {
        private static MeshGroup Wall(float x, bool isWater = false) => new()
        {
            Vertices =
            [
                new MeshVertex(new Vector3(x, -10f, -10f), Vector3.UnitX, Vector2.Zero, 0),
                new MeshVertex(new Vector3(x, 10f, -10f), Vector3.UnitX, Vector2.Zero, 0),
                new MeshVertex(new Vector3(x, 0f, 10f), Vector3.UnitX, Vector2.Zero, 0),
            ],
            Indices = [0, 1, 2],
            MinBounds = new Vector3(x, -10f, -10f),
            MaxBounds = new Vector3(x, 10f, 10f),
            IsWater = isWater
        };

        private static MeshGroup Floor(float y, string environmentId) => new()
        {
            Vertices =
            [
                new MeshVertex(new Vector3(-10f, y, -10f), Vector3.UnitY, Vector2.Zero, 0),
                new MeshVertex(new Vector3(10f, y, -10f), Vector3.UnitY, Vector2.Zero, 0),
                new MeshVertex(new Vector3(0f, y, 10f), Vector3.UnitY, Vector2.Zero, 0),
            ],
            Indices = [0, 1, 2],
            MinBounds = new Vector3(-10f, y, -10f),
            MaxBounds = new Vector3(10f, y, 10f),
            EnvironmentId = environmentId
        };

        [Fact]
        public void ReleasedMeshes_AreRayTestedThroughTheKeptPositions()
        {
            // #576: once a zone is on the GPU its vertex arrays go; sun occlusion and floor tests read the kept positions.
            var zone = new ZoneGeometry();
            var wall = Wall(5f);
            var floor = Floor(-2f, string.Empty);
            zone.MeshGroups.Add(wall);
            zone.MeshGroups.Add(floor);
            wall.ReleaseRenderData(keepRayMesh: true);
            floor.ReleaseRenderData(keepRayMesh: true);
            Assert.Empty(wall.Vertices);

            Assert.True(ZoneRaycaster.IsOccluded(zone, Vector3.Zero, Vector3.UnitX, 100f));
            Assert.False(ZoneRaycaster.IsOccluded(zone, Vector3.Zero, -Vector3.UnitX, 100f));
            Assert.Same(floor, ZoneRaycaster.FindFloor(zone, Vector3.Zero, 10f));
        }

        /// <summary>
        /// #1575: a glow shows as far as its light does. The wall is a triangle at x = 5 whose edges meet at z = 10; retail
        /// draws no glow for a lamp behind a pillar, a fainter one for a light its lantern's frame hides in part.
        /// </summary>
        [Theory]
        [InlineData(10f, 0f, 0.2f, 0f)]     // the wall stands between
        [InlineData(5.15f, 0f, 0.2f, 1f)]   // the wall is within the light's size: part of the lamp
        [InlineData(5.5f, 0f, 0.2f, 0f)]    // a frame around a small light
        [InlineData(-10f, 0f, 0.2f, 1f)]    // the other way
        [InlineData(10f, 19.6f, 0.5f, 0.7f)] // just inside the wall's tip: most of the light shows around it
        [InlineData(0.5f, 0f, 0.2f, 1f)]    // the eye is at the lamp
        public void VisibleShare_FollowsWhatHidesTheLight(float x, float z, float size, float expected)
        {
            var zone = new ZoneGeometry();
            zone.MeshGroups.Add(Wall(5f));
            float share = ZoneRaycaster.VisibleShare([new(zone.MeshGroups, Matrix4x4.Identity)], Vector3.Zero, new Vector3(x, 0f, z), Vector3.UnitZ, Vector3.UnitY, size);
            Assert.InRange(share, expected - 0.05f, expected + 0.05f);
        }

        /// <summary>#1575: a single-sided wall is not drawn from behind, so it does not hide a light there.</summary>
        [Theory]
        [InlineData(0f, 10f, false, 0f)]
        [InlineData(10f, 0f, false, 1f)]
        [InlineData(10f, 0f, true, 0f)]
        public void VisibleShare_SeesThroughTheBackOfASingleSidedWall(float eyeX, float sourceX, bool noCull, float expected)
        {
            var zone = new ZoneGeometry();
            var wall = Wall(5f);
            wall.NoCull = noCull;
            zone.MeshGroups.Add(wall);
            Assert.Equal(expected, ZoneRaycaster.VisibleShare([new(zone.MeshGroups, Matrix4x4.Identity)], new Vector3(eyeX, 0f, 0f), new Vector3(sourceX, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, 0.2f));
        }

        /// <summary>#1575: a set hides a light where it is drawn (an open door does not), and cutouts and undrawn groups don't.</summary>
        [Fact]
        public void VisibleShare_TestsWhatIsDrawnWhereItIsDrawn()
        {
            var wall = Wall(5f);
            float Share(RayMeshSet set)
            {
                float share = ZoneRaycaster.VisibleShare([set], Vector3.Zero, new Vector3(10f, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, 0.2f);
                Assert.Equal(share, ZoneRaycaster.VisibleShare([set.Blocking()], Vector3.Zero, new Vector3(10f, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, 0.2f));
                return share;
            }

            Assert.Equal(0f, Share(new([wall], Matrix4x4.Identity)));
            Assert.Equal(1f, Share(new([wall], Matrix4x4.CreateTranslation(0f, 0f, 500f))));
            Assert.Equal(1f, Share(new([wall], Matrix4x4.CreateRotationY(MathF.PI / 2))));
            Assert.Equal(1f, Share(new([wall], Matrix4x4.Identity, _ => false)));
            wall.IsFoliage = true;
            Assert.Equal(1f, Share(new([wall], Matrix4x4.Identity)));
            Assert.Equal(0f, Share(new([wall], Matrix4x4.Identity, SolidCutouts: true))); // a door
        }

        [Fact]
        public void FindFloor_ReturnsTheNearestSurfaceBelow()
        {
            var zone = new ZoneGeometry();
            zone.MeshGroups.Add(Floor(-20f, "deep"));
            zone.MeshGroups.Add(Floor(-2f, "ev01"));
            zone.MeshGroups.Add(Floor(5f, "ceiling"));

            Assert.Equal("ev01", ZoneRaycaster.FindFloor(zone, Vector3.Zero, 500f)?.EnvironmentId);
            Assert.Null(ZoneRaycaster.FindFloor(zone, new Vector3(50f, 0f, 0f), 500f));
            Assert.Null(ZoneRaycaster.FindFloor(zone, Vector3.Zero, 1f));
        }

        [Fact]
        public void IsOccluded_HitsSolidGeometryInFrontWithinRange()
        {
            var zone = new ZoneGeometry();
            zone.MeshGroups.Add(Wall(10f));

            Assert.True(ZoneRaycaster.IsOccluded(zone, Vector3.Zero, Vector3.UnitX, 900f));
            Assert.False(ZoneRaycaster.IsOccluded(zone, Vector3.Zero, -Vector3.UnitX, 900f));
            Assert.False(ZoneRaycaster.IsOccluded(zone, Vector3.Zero, Vector3.UnitX, 5f));
            Assert.False(ZoneRaycaster.IsOccluded(zone, Vector3.Zero, Vector3.Normalize(new Vector3(1f, 5f, 0f)), 900f));
        }

        [Fact]
        public void IsOccluded_IgnoresWaterSurfaces()
        {
            var zone = new ZoneGeometry();
            zone.MeshGroups.Add(Wall(10f, isWater: true));

            Assert.False(ZoneRaycaster.IsOccluded(zone, Vector3.Zero, Vector3.UnitX, 900f));
        }
    }
}
