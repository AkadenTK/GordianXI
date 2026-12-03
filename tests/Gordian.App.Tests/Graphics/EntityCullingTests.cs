// tests/Gordian.App.Tests/Graphics/EntityCullingTests.cs
using System;
using System.Collections.Generic;
using System.Numerics;
using Gordian.App.Graphics;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Engine.Graphics;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// The box an entity is frustum-culled against (#752): its model's own box, turned, scaled and placed as the model is
    /// drawn, never smaller than the fixed box every entity used before.
    /// </summary>
    public class EntityCullingTests
    {
        /// <summary>The renderer's raw model space (Y down) to display space (Y up) flip.</summary>
        private static readonly Matrix4x4 EntityRotMatrix = new(
            1.0f, 0.0f, 0.0f, 0.0f,
            0.0f, -1.0f, 0.0f, 0.0f,
            0.0f, 0.0f, -1.0f, 0.0f,
            0.0f, 0.0f, 0.0f, 1.0f);

        /// <summary>A model whose one mesh spans <paramref name="min"/> to <paramref name="max"/> in raw model space.</summary>
        private static EntityModel Model(Vector3 min, Vector3 max, Skeleton? skeleton = null)
        {
            var model = new EntityModel { Name = "Test", Skeleton = skeleton };
            model.AnimatedMeshGroups.Add(new AnimatedMeshGroup
            {
                Vertices = new AnimatedMeshVertex[1],
                Indices = new[] { 0, 0, 0 },
                MinBounds = min,
                MaxBounds = max,
            });
            model.UpdateBounds();
            return model;
        }

        /// <summary>A Starlight-tree-sized model: 6 yalms across and 10 tall (raw model space is Y down).</summary>
        private static EntityModel Tree() => Model(new Vector3(-3f, -10f, -3f), new Vector3(3f, 0f, 3f));

        private static Matrix4x4 ModelToWorld(Vector3 position, float scale = 1f, float headingRadians = 0f) =>
            EntityRotMatrix * Matrix4x4.CreateScale(scale) * Matrix4x4.CreateRotationY(-headingRadians - MathF.PI) * Matrix4x4.CreateTranslation(position);

        private static EntityRenderer.ModelBox BoxOf(EntityModel model) =>
            EntityRenderer.ModelCullBox(model, idle: null, new SkeletonPoseEvaluator.PoseBuffer());

        /// <summary>An eye 9 yalms up looking level along +Z: the ground within a few yalms ahead is below the view.</summary>
        private static BoundingFrustum LevelView()
        {
            var camera = new ViewportCamera();
            camera.SetEventView(new Vector3(0f, 9f, -5f), new Vector3(0f, 9f, 10f), MathF.PI / 3f, 0f, 16f / 9f);
            return camera.Frustum;
        }

        [Fact]
        public void TallModel_StaysDrawnWhileItsTopIsInView()
        {
            var frustum = LevelView();
            var position = new Vector3(0f, 0f, 3f);
            Assert.False(frustum.IntersectsBox(position + EntityRenderer.MinimumCullBoxMin, position + EntityRenderer.MinimumCullBoxMax));

            var (min, max) = EntityRenderer.WorldCullBox(BoxOf(Tree()), ModelToWorld(position), position);

            Assert.True(frustum.IntersectsBox(min, max));
        }

        [Fact]
        public void TallModel_BehindTheCamera_IsCulled()
        {
            var position = new Vector3(0f, 0f, -30f);

            var (min, max) = EntityRenderer.WorldCullBox(BoxOf(Tree()), ModelToWorld(position), position);

            Assert.False(LevelView().IntersectsBox(min, max));
        }

        [Fact]
        public void ModelBox_IsTheMeshBoundsWithTheMargin()
        {
            var box = BoxOf(Tree());

            // The largest side is 10 yalms: a tenth of it is more than the minimum margin.
            Assert.Equal(new Vector3(-4f, -11f, -4f), box.Min);
            Assert.Equal(new Vector3(4f, 1f, 4f), box.Max);
        }

        [Fact]
        public void SmallModel_KeepsTheMinimumBox()
        {
            var position = new Vector3(5f, 1f, 7f);
            var tiny = Model(new Vector3(-0.005f, -0.01f, -0.005f), new Vector3(0.005f, 0f, 0.005f));

            var (min, max) = EntityRenderer.WorldCullBox(BoxOf(tiny), ModelToWorld(position), position);

            // Only the quarter-yalm margin under its feet reaches past the minimum box.
            Assert.Equal(position + new Vector3(-1f, -EntityRenderer.CullMarginYalms, -1f), min);
            Assert.Equal(position + EntityRenderer.MinimumCullBoxMax, max);
        }

        [Fact]
        public void NoModel_TakesTheMinimumBox()
        {
            var position = new Vector3(5f, 1f, 7f);

            var (min, max) = EntityRenderer.WorldCullBox(null, ModelToWorld(position), position);

            Assert.Equal((position + EntityRenderer.MinimumCullBoxMin, position + EntityRenderer.MinimumCullBoxMax), (min, max));
        }

        [Fact]
        public void LongModel_TurnsWithItsHeading()
        {
            // 20 yalms nose to tail along the model's X (its front), 2 wide: an airship or a wyrm.
            var box = BoxOf(Model(new Vector3(-10f, -4f, -1f), new Vector3(10f, 0f, 1f)));

            var (alongMin, alongMax) = EntityRenderer.WorldCullBox(box, ModelToWorld(Vector3.Zero), Vector3.Zero);
            var (turnedMin, turnedMax) = EntityRenderer.WorldCullBox(box, ModelToWorld(Vector3.Zero, headingRadians: MathF.PI / 2f), Vector3.Zero);

            // 20 by 2 with a 2-yalm margin (a tenth of 20) on every side.
            Assert.Equal(24f, alongMax.X - alongMin.X, 3);
            Assert.Equal(6f, alongMax.Z - alongMin.Z, 3);
            Assert.Equal(24f, turnedMax.Z - turnedMin.Z, 3);
            Assert.Equal(6f, turnedMax.X - turnedMin.X, 3);
        }

        [Fact]
        public void ModelBox_ScalesWithTheEntity()
        {
            var (min, max) = EntityRenderer.WorldCullBox(BoxOf(Tree()), ModelToWorld(Vector3.Zero, scale: 2f), Vector3.Zero);

            Assert.Equal(22f, max.Y, 3);
            Assert.Equal(-2f, min.Y, 3);
            Assert.Equal(16f, max.X - min.X, 3);
        }

        [Fact]
        public void IdleLift_GrowsTheBox()
        {
            // One joint the idle loop lifts 3 yalms (Y down: -3), as a flyer hovers.
            var skeleton = new Skeleton(new List<SkeletonJoint> { new(-1, Quaternion.Identity, Vector3.Zero) });
            var idle = new AnimationClip
            {
                Name = "idl0",
                NumFrames = 2,
                KeyFrameDuration = 1f,
                Tracks = new Dictionary<int, BoneAnimationTrack>
                {
                    [0] = new BoneAnimationTrack
                    {
                        JointIndex = 0,
                        Rotations = new[] { Quaternion.Identity, Quaternion.Identity },
                        Translations = new[] { new Vector3(0f, -3f, 0f), new Vector3(0f, -3f, 0f) },
                        Scales = new[] { Vector3.One, Vector3.One },
                    },
                },
            };
            var bird = Model(new Vector3(-0.5f, -1f, -0.5f), new Vector3(0.5f, 0f, 0.5f), skeleton);

            var box = EntityRenderer.ModelCullBox(bird, idle, new SkeletonPoseEvaluator.PoseBuffer());

            // The mesh's top at 1 yalm rises with the joint to 4 and its feet stay, plus a tenth of the 4 yalms.
            Assert.Equal(-4.4f, box.Min.Y, 3);
            Assert.Equal(0.4f, box.Max.Y, 3);
        }

        [Fact]
        public void TransformBox_HoldsATurnedBox()
        {
            var turn = Matrix4x4.CreateRotationY(MathF.PI / 4f) * Matrix4x4.CreateTranslation(1f, 2f, 3f);

            var (min, max) = EntityRenderer.TransformBox(new Vector3(-1f, 0f, -1f), new Vector3(1f, 1f, 1f), turn);

            float diagonal = MathF.Sqrt(2f);
            Assert.Equal(1f - diagonal, min.X, 4);
            Assert.Equal(2f, min.Y, 4);
            Assert.Equal(3f - diagonal, min.Z, 4);
            Assert.Equal(1f + diagonal, max.X, 4);
            Assert.Equal(3f, max.Y, 4);
        }

        [Fact]
        public void ModelBox_Transform_MovesARiderOntoItsSeat()
        {
            var rider = new EntityRenderer.ModelBox(new Vector3(-0.5f, -2f, -0.5f), new Vector3(0.5f, 0f, 0.5f));

            var seated = rider.Transform(Matrix4x4.CreateTranslation(0f, -1.2f, 0f));

            Assert.Equal(-3.2f, seated.Min.Y, 4);
            Assert.Equal(-1.2f, seated.Max.Y, 4);
        }
    }
}
