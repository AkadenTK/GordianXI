// src/Gordian.App/Graphics/EntityRenderer.Culling.cs
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using Gordian.Core.Animation;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// The box each entity is frustum-culled against (#752). Until #752 every entity was culled against one fixed box at its
    /// feet (<see cref="MinimumCullBoxMin"/> to <see cref="MinimumCullBoxMax"/>), so a model larger than that went out of view
    /// while most of it was still on screen: the Starlight Celebration trees LandSandBoat spawns in Northern San d'Oria
    /// (looks 0x04DB / 0x04DC) popped with small camera moves. Now each model has its own box (<see cref="CullBox"/>), cached
    /// per model, turned, scaled and placed as the model is drawn; a mounted or seated entity's box also holds its mount or
    /// chair. Name plates, shadows and blur auras are queued only for an entity that passes this test.
    /// </summary>
    public sealed partial class EntityRenderer
    {
        /// <summary>
        /// A box in raw model space (Y down, as <see cref="EntityModel.MinBounds"/>), about the model's origin and at its
        /// authored size.
        /// </summary>
        internal readonly record struct ModelBox(Vector3 Min, Vector3 Max)
        {
            /// <summary>The smallest box holding both.</summary>
            public ModelBox Union(in ModelBox other) => new(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));

            /// <summary>The axis-aligned box holding this one moved by <paramref name="transform"/>.</summary>
            public ModelBox Transform(in Matrix4x4 transform)
            {
                var (min, max) = TransformBox(Min, Max, transform);
                return new ModelBox(min, max);
            }
        }

        /// <summary>
        /// The smallest box an entity is culled against, about its feet in display space (yalms, Y up): the fixed box every
        /// entity used before #752. A model smaller than this, a Home Point's one-triangle body (<see cref="EntityModel.HasNoBody"/>)
        /// among them, keeps it, so nothing is culled sooner than it was.
        /// </summary>
        internal static readonly Vector3 MinimumCullBoxMin = new(-1.0f, -0.2f, -1.0f);

        /// <summary>The top corner of <see cref="MinimumCullBoxMin"/>'s box.</summary>
        internal static readonly Vector3 MinimumCullBoxMax = new(1.0f, 2.2f, 1.0f);

        /// <summary>
        /// The least a model's cull box reaches beyond its posed bounds on every side (yalms, before the entity's size scale),
        /// for limbs and props a motion swings further than its idle loop does. PROVISIONAL: no retail measurement (#752).
        /// </summary>
        internal const float CullMarginYalms = 0.25f;

        /// <summary>
        /// The margin as a share of the model's largest side, when that is more than <see cref="CullMarginYalms"/>: a large
        /// monster's swing reaches further than a small one's. PROVISIONAL: no retail measurement (#752).
        /// </summary>
        internal const float CullMarginShare = 0.1f;

        /// <summary>Each model's cull box (<see cref="ModelCullBox"/>), worked out the first time the model is culled.</summary>
        private readonly ConditionalWeakTable<EntityModel, StrongBox<ModelBox>> _cullBoxByModel = new();

        /// <summary>The pose the idle loop is sampled into while a model's cull box is worked out (render thread only).</summary>
        private readonly SkeletonPoseEvaluator.PoseBuffer _cullPose = new();

        /// <summary>
        /// The cull box of each entity drawn on a mount or a chair, rider and seat together (<see cref="RideCullBox"/>): from the
        /// last frame it was drawn, since the test comes before the ride is posed.
        /// </summary>
        private readonly Dictionary<uint, ModelBox> _rideCullBoxes = new();

        /// <summary>A model's cull box, cached per model.</summary>
        private ModelBox CullBox(EntityModel model)
        {
            if (_cullBoxByModel.TryGetValue(model, out var cached)) return cached.Value;
            var idle = model.Skeleton is { Count: > 0 } ? NpcStanceResolver.ResolveTargetClip(model, AnimationCategory.Idle) : null;
            var box = ModelCullBox(model, idle, _cullPose);
            _cullBoxByModel.AddOrUpdate(model, new StrongBox<ModelBox>(box));
            return box;
        }

        /// <summary>
        /// A model's cull box: its bind-pose mesh bounds, grown by as far as its joints move beyond their bind-pose extent over
        /// <paramref name="idle"/> (flyers hover in their idle: a Colibri's bind pose tops out at 0.71 yalms against 2.11-2.29
        /// idling, see <see cref="CursorHeight"/>), then by the margin (<see cref="CullMarginYalms"/>,
        /// <see cref="CullMarginShare"/>). The loop is sampled at <see cref="CursorHeightSamples"/> points into
        /// <paramref name="pose"/>.
        /// </summary>
        internal static ModelBox ModelCullBox(EntityModel model, AnimationClip? idle, SkeletonPoseEvaluator.PoseBuffer pose)
        {
            // A model with no mesh keeps its bounds unset (min over max): it takes the minimum box alone.
            var min = model.MinBounds.X <= model.MaxBounds.X ? model.MinBounds : Vector3.Zero;
            var max = model.MinBounds.X <= model.MaxBounds.X ? model.MaxBounds : Vector3.Zero;

            if (idle != null && model.Skeleton is { Count: > 0 } skeleton)
            {
                var (bindMin, bindMax) = JointExtent(SkeletonPoseEvaluator.EvaluatePose(skeleton, null, 0f, loop: false, into: pose).Translations);
                Vector3 below = Vector3.Zero, above = Vector3.Zero;
                for (int i = 0; i < CursorHeightSamples; i++)
                {
                    var sample = SkeletonPoseEvaluator.EvaluatePose(skeleton, idle, i * idle.DurationSeconds / CursorHeightSamples, loop: true, into: pose);
                    var (jointMin, jointMax) = JointExtent(sample.Translations);
                    below = Vector3.Min(below, jointMin - bindMin);
                    above = Vector3.Max(above, jointMax - bindMax);
                }
                min += below;
                max += above;
            }

            var size = max - min;
            float margin = MathF.Max(CullMarginYalms, CullMarginShare * MathF.Max(size.X, MathF.Max(size.Y, size.Z)));
            return new ModelBox(min - new Vector3(margin), max + new Vector3(margin));
        }

        /// <summary>
        /// The cull box of an entity drawn on a mount or chair (<paramref name="ride"/>): the rider's box moved onto its seat,
        /// with the mount's at the ride's scale and, for a mount leaving after a dismount, as far ahead as it has run.
        /// <paramref name="riderScale"/> is the entity's draw scale, which the mount's run is not scaled by.
        /// </summary>
        private ModelBox RideCullBox(EntityModel rider, in MountRide ride, float riderScale)
        {
            var mount = Matrix4x4.CreateScale(ride.Scale) * Matrix4x4.CreateTranslation(ride.ForwardYalms / riderScale, 0f, 0f);
            return CullBox(rider).Transform(ride.RiderShift).Union(CullBox(ride.Mount).Transform(mount));
        }

        /// <summary>
        /// Where an entity's cull box lies in display space: <paramref name="box"/> through its model-to-display transform
        /// (<paramref name="modelToWorld"/>: the flip to Y up, size scale, heading and position), never smaller than the minimum
        /// box at <paramref name="position"/>.
        /// </summary>
        internal static (Vector3 Min, Vector3 Max) WorldCullBox(in ModelBox? box, in Matrix4x4 modelToWorld, Vector3 position)
        {
            Vector3 min = position + MinimumCullBoxMin, max = position + MinimumCullBoxMax;
            if (box is not { } model) return (min, max);
            var (placedMin, placedMax) = TransformBox(model.Min, model.Max, modelToWorld);
            return (Vector3.Min(min, placedMin), Vector3.Max(max, placedMax));
        }

        /// <summary>
        /// The axis-aligned box holding the box <paramref name="min"/>-<paramref name="max"/> moved by an affine
        /// <paramref name="transform"/> (row vectors, as <see cref="Vector3.Transform(Vector3, Matrix4x4)"/>): its centre
        /// moved, its half sizes spread over the axes by the absolute linear part.
        /// </summary>
        internal static (Vector3 Min, Vector3 Max) TransformBox(Vector3 min, Vector3 max, in Matrix4x4 transform)
        {
            var centre = Vector3.Transform((min + max) * 0.5f, transform);
            var half = (max - min) * 0.5f;
            var spread = new Vector3(
                MathF.Abs(transform.M11) * half.X + MathF.Abs(transform.M21) * half.Y + MathF.Abs(transform.M31) * half.Z,
                MathF.Abs(transform.M12) * half.X + MathF.Abs(transform.M22) * half.Y + MathF.Abs(transform.M32) * half.Z,
                MathF.Abs(transform.M13) * half.X + MathF.Abs(transform.M23) * half.Y + MathF.Abs(transform.M33) * half.Z);
            return (centre - spread, centre + spread);
        }

        /// <summary>The box holding every joint position of a pose.</summary>
        private static (Vector3 Min, Vector3 Max) JointExtent(Vector3[] translations)
        {
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            foreach (var t in translations)
            {
                min = Vector3.Min(min, t);
                max = Vector3.Max(max, t);
            }
            return (min, max);
        }
    }
}
