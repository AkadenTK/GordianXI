// src/Gordian.Engine/Graphics/BoxBounds.cs
using System;
using System.Numerics;

namespace Gordian.Engine.Graphics
{
    /// <summary>Axis-aligned bounding boxes moved by a transform, for frustum culling (<see cref="BoundingFrustum.IntersectsBox"/>).</summary>
    public static class BoxBounds
    {
        /// <summary>
        /// The axis-aligned box holding the box <paramref name="min"/>-<paramref name="max"/> moved by an affine
        /// <paramref name="transform"/> (row vectors, as <see cref="Vector3.Transform(Vector3, Matrix4x4)"/>): its centre moved,
        /// its half sizes spread over the axes by the absolute linear part. The same box as the transformed eight corners'.
        /// </summary>
        public static (Vector3 Min, Vector3 Max) Transform(Vector3 min, Vector3 max, in Matrix4x4 transform)
        {
            var centre = Vector3.Transform((min + max) * 0.5f, transform);
            var half = (max - min) * 0.5f;
            var spread = new Vector3(
                MathF.Abs(transform.M11) * half.X + MathF.Abs(transform.M21) * half.Y + MathF.Abs(transform.M31) * half.Z,
                MathF.Abs(transform.M12) * half.X + MathF.Abs(transform.M22) * half.Y + MathF.Abs(transform.M32) * half.Z,
                MathF.Abs(transform.M13) * half.X + MathF.Abs(transform.M23) * half.Y + MathF.Abs(transform.M33) * half.Z);
            return (centre - spread, centre + spread);
        }
    }
}
