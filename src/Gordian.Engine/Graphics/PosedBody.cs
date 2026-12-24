// src/Gordian.Engine/Graphics/PosedBody.cs
using System;
using System.Buffers;
using System.Numerics;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;

namespace Gordian.Engine.Graphics
{
    /// <summary>
    /// A character, monster or mount as drawn this frame: its model in its pose, without the weapon slots in
    /// <paramref name="HiddenWeaponSlots"/>. The pose is the renderer's own and good until the next frame.
    /// <paramref name="Min"/> and <paramref name="Max"/> are a box around it in that pose (display space).
    /// </summary>
    public readonly record struct DrawnBody(EntityModel Model, SkeletonPoseEvaluator.EvaluatedPose Pose, Matrix4x4 World, int HiddenWeaponSlots, Vector3 Min, Vector3 Max)
    {
        /// <summary>Whether the body's box touches the way from <paramref name="eye"/> to a light of <paramref name="size"/> yalms.</summary>
        public bool MayHide(Vector3 eye, Vector3 source, float size)
        {
            Vector3 along = source - eye;
            var margin = new Vector3(size * GlowRayScene.LightDiscScale);
            return ZoneRaycaster.RayHitsBox(eye, new Vector3(1.0f / along.X, 1.0f / along.Y, 1.0f / along.Z), Min - margin, Max + margin, 1.0f);
        }
    }

    /// <summary>
    /// A <see cref="DrawnBody"/> with its own copy of the pose, so another thread can test rays against it (#1575). It is
    /// skinned when a ray first comes near. Its arrays are rented: <see cref="GlowRayScene"/> disposes it.
    /// </summary>
    public sealed class PosedBody : IDisposable
    {
        private readonly DrawnBody _body;
        private readonly int _joints;
        private readonly int _scaledJoints;
        private readonly Quaternion[] _rotations;
        private readonly Vector3[] _translations;
        private readonly Vector3[] _scales;
        private Vector3[]? _positions;
        private Vector3 _min, _max;

        /// <summary>Copies the pose; call it in the frame <paramref name="body"/> was drawn.</summary>
        public PosedBody(in DrawnBody body)
        {
            _body = body with { Pose = default };
            var pose = body.Pose;
            _joints = pose.Rotations.Length;
            _scaledJoints = Math.Min(pose.Scales.Length, _joints);
            _rotations = ArrayPool<Quaternion>.Shared.Rent(_joints);
            _translations = ArrayPool<Vector3>.Shared.Rent(_joints);
            _scales = ArrayPool<Vector3>.Shared.Rent(_joints);
            pose.Rotations.CopyTo(_rotations, 0);
            pose.Translations.AsSpan(0, _joints).CopyTo(_translations);
            pose.Scales.AsSpan(0, _scaledJoints).CopyTo(_scales);
        }

        /// <summary>Closes the rays from <paramref name="eye"/> the body stops (<see cref="ZoneRaycaster"/>); its faces draw from both sides.</summary>
        internal int CloseRays(Span<Vector3> rays, int open, Vector3 eye, Vector3 along, float radius, float reach)
        {
            var inverse = new Vector3(1.0f / along.X, 1.0f / along.Y, 1.0f / along.Z);
            var margin = new Vector3(radius);
            if (!ZoneRaycaster.RayHitsBox(eye, inverse, _body.Min - margin, _body.Max + margin, reach)) return open;
            var positions = _positions ?? Skin();
            if (!ZoneRaycaster.RayHitsBox(eye, inverse, _min - margin, _max + margin, reach)) return open;

            int first = 0;
            foreach (var group in _body.Model.AnimatedMeshGroups)
            {
                if (!IsDrawn(group)) continue;
                var indices = group.Indices;
                for (int i = 0; i + 2 < indices.Length && open > 0; i += 3)
                {
                    open = ZoneRaycaster.CloseRays(rays, open, eye, positions[first + indices[i]], positions[first + indices[i + 1]], positions[first + indices[i + 2]], reach, noCull: true);
                }
                first += group.Vertices.Length;
            }
            return open;
        }

        private bool IsDrawn(AnimatedMeshGroup group) => !EntityModel.IsWeaponSlotHidden(_body.HiddenWeaponSlots, group.WeaponSlot);

        /// <summary>Skins the drawn pieces' vertices into display space, one piece after another, as the skinning shader does.</summary>
        private Vector3[] Skin()
        {
            int count = 0;
            foreach (var group in _body.Model.AnimatedMeshGroups)
            {
                if (IsDrawn(group)) count += group.Vertices.Length;
            }
            var positions = ArrayPool<Vector3>.Shared.Rent(count);
            _min = new Vector3(float.MaxValue);
            _max = new Vector3(float.MinValue);
            int at = 0;
            foreach (var group in _body.Model.AnimatedMeshGroups)
            {
                if (!IsDrawn(group)) continue;
                foreach (ref readonly var v in group.Vertices.AsSpan())
                {
                    Vector3 posed = SkeletonPoseEvaluator.SkinPosition(v.Position0, v.Position1, v.Weight0, v.Weight1, v.Joint0, v.Joint1,
                        _rotations.AsSpan(0, _joints), _translations.AsSpan(0, _joints), _scales.AsSpan(0, _scaledJoints));
                    posed = Vector3.Transform(posed, _body.World);
                    _min = Vector3.Min(_min, posed);
                    _max = Vector3.Max(_max, posed);
                    positions[at++] = posed;
                }
            }
            return _positions = positions;
        }

        public void Dispose()
        {
            ArrayPool<Quaternion>.Shared.Return(_rotations);
            ArrayPool<Vector3>.Shared.Return(_translations);
            ArrayPool<Vector3>.Shared.Return(_scales);
            if (_positions != null) ArrayPool<Vector3>.Shared.Return(_positions);
        }
    }
}
