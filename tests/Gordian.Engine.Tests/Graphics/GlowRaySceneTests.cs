// tests/Gordian.Engine.Tests/Graphics/GlowRaySceneTests.cs
using System.Numerics;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Engine.Graphics;
using Xunit;

namespace Gordian.Engine.Tests.Graphics
{
    public class GlowRaySceneTests
    {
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
            zone.MeshGroups.Add(ZoneRaycasterTests.Wall(5f));
            float share = Share([new(zone.MeshGroups, Matrix4x4.Identity)], null, Vector3.Zero, new Vector3(x, 0f, z), Vector3.UnitZ, Vector3.UnitY, size);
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
            var wall = ZoneRaycasterTests.Wall(5f);
            wall.NoCull = noCull;
            zone.MeshGroups.Add(wall);
            Assert.Equal(expected, Share([new(zone.MeshGroups, Matrix4x4.Identity)], null, new Vector3(eyeX, 0f, 0f), new Vector3(sourceX, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, 0.2f));
        }

        /// <summary>#1575: a set hides a light where it is drawn (an open door does not), and cutouts and undrawn groups don't.</summary>
        [Fact]
        public void VisibleShare_TestsWhatIsDrawnWhereItIsDrawn()
        {
            var wall = ZoneRaycasterTests.Wall(5f);
            float Share(RayMeshSet set) => GlowRaySceneTests.Share([set], null, Vector3.Zero, new Vector3(10f, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, 0.2f);

            Assert.Equal(0f, Share(new([wall], Matrix4x4.Identity)));
            Assert.Equal(1f, Share(new([wall], Matrix4x4.CreateTranslation(0f, 0f, 500f))));
            Assert.Equal(1f, Share(new([wall], Matrix4x4.CreateRotationY(MathF.PI / 2))));
            Assert.Equal(1f, Share(new([wall], Matrix4x4.Identity, _ => false)));
            wall.IsFoliage = true;
            Assert.Equal(1f, Share(new([wall], Matrix4x4.Identity)));
            Assert.Equal(0f, Share(new([wall], Matrix4x4.Identity, SolidCutouts: true))); // a door
        }

        /// <summary>#1575: a character hides a light where its pose puts it, less its hidden weapons.</summary>
        [Fact]
        public void VisibleShare_IsHiddenByACharacterAsPosedAndPlaced()
        {
            var model = new EntityModel();
            var corners = new[] { new Vector3(0f, -20f, -20f), new Vector3(0f, 20f, -20f), new Vector3(0f, 0f, 20f) };
            model.AnimatedMeshGroups.Add(new AnimatedMeshGroup
            {
                Vertices = Array.ConvertAll(corners, c => new AnimatedMeshVertex(c * 0.5f, c * 0.5f, default, default, 0.5f, 0.5f, 0, 1, default, 0)),
                Indices = [0, 1, 2],
                WeaponSlot = 0,
            });
            float Seen(Vector3 joint, Vector3 at, int hiddenWeapons = 0)
            {
                var pose = new SkeletonPoseEvaluator.EvaluatedPose([Quaternion.Identity, Quaternion.Identity], [joint, joint]);
                var body = new DrawnBody(model, pose, Matrix4x4.CreateTranslation(at), hiddenWeapons, new Vector3(-1000f), new Vector3(1000f));
                return Share([], body, Vector3.Zero, new Vector3(10f, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, 0.2f);
            }

            Assert.Equal(0f, Seen(Vector3.Zero, new Vector3(5f, 0f, 0f)));
            Assert.Equal(0f, Seen(new Vector3(5f, 0f, 0f), Vector3.Zero));
            Assert.Equal(1f, Seen(new Vector3(0f, 0f, 100f), new Vector3(5f, 0f, 0f)));   // the pose takes it aside
            Assert.Equal(1f, Seen(Vector3.Zero, new Vector3(15f, 0f, 0f)));               // behind the light
            Assert.Equal(1f, Seen(Vector3.Zero, new Vector3(5f, 0f, 0f), hiddenWeapons: 1));
        }

        /// <summary>#1575: the body is skinned as the drawn one is, from its own copy of a pose the next frame overwrites.</summary>
        [Fact]
        public void PosedBody_KeepsThePoseItWasMadeWith()
        {
            // Two joints with unequal weights, a turn and a scale. The positions are weighted already.
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2);
            Quaternion[] rotations = [turn, turn];
            Vector3[] translations = [new(2f, 0f, 0f), new(6f, 0f, 0f)], scales = [new(10f), new(5f)];
            var corners = new[] { new Vector3(-1f, -2f, 0f), new Vector3(-1f, 2f, 0f), new Vector3(1f, 0f, 0f) };
            var model = new EntityModel();
            model.AnimatedMeshGroups.Add(new AnimatedMeshGroup
            {
                Vertices = Array.ConvertAll(corners, c => new AnimatedMeshVertex(c * 0.25f, c * 0.75f, default, default, 0.25f, 0.75f, 0, 1, default, 0)),
                Indices = [0, 1, 2],
            });
            var drawn = new DrawnBody(model, new SkeletonPoseEvaluator.EvaluatedPose(rotations, translations, scales), Matrix4x4.Identity, 0, new Vector3(-1000f), new Vector3(1000f));
            float Seen(float reach)
            {
                using var scene = new GlowRayScene([], [new PosedBody(drawn)]);
                return scene.VisibleShare(Vector3.Zero, new Vector3(reach, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, 0.05f);
            }

            // The triangle stands across the way at x = 0.25 * 2 + 0.75 * 6 = 5.
            Assert.Equal(1f, Seen(4.9f));
            Assert.Equal(0f, Seen(5.1f));

            using var kept = new GlowRayScene([], [new PosedBody(drawn)]);
            Array.Fill(translations, new Vector3(0f, 0f, 500f));
            Array.Fill(rotations, Quaternion.Identity);
            Array.Fill(scales, Vector3.Zero);
            Assert.Equal(0f, kept.VisibleShare(Vector3.Zero, new Vector3(10f, 0f, 0f), Vector3.UnitZ, Vector3.UnitY, 0.05f));
        }

        /// <summary>#1575: only bodies whose box touches the way to the light are looked at.</summary>
        [Theory]
        [InlineData(5f, 0f, true)]
        [InlineData(5f, 1.2f, true)]   // within the light's disc
        [InlineData(5f, 3f, false)]
        [InlineData(15f, 0f, false)]
        [InlineData(-5f, 0f, false)]
        public void MayHide_IsTheBoxOnTheWayToTheLight(float x, float z, bool expected)
        {
            var middle = new Vector3(x, 0f, z);
            var body = new DrawnBody(new EntityModel(), default, Matrix4x4.Identity, 0, middle - Vector3.One, middle + Vector3.One);
            Assert.Equal(expected, body.MayHide(Vector3.Zero, new Vector3(10f, 0f, 0f), 0.2f));
        }

        private static float Share(RayMeshSet[] meshes, DrawnBody? body, Vector3 eye, Vector3 source, Vector3 right, Vector3 up, float size)
        {
            using var scene = new GlowRayScene(meshes, body is { } drawn ? [new PosedBody(drawn)] : null);
            return scene.VisibleShare(eye, source, right, up, size);
        }
    }
}
