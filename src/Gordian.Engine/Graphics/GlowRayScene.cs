// src/Gordian.Engine/Graphics/GlowRayScene.cs
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using Gordian.Core.Resources.Models;

namespace Gordian.Engine.Graphics
{
    /// <summary>
    /// Meshes a ray is tested against (<see cref="GlowRayScene"/>), drawn with <paramref name="World"/>, a turn
    /// and a move; <paramref name="IsDrawn"/> leaves out the groups not drawn now. Called off the render thread.
    /// <paramref name="SolidCutouts"/> is for doors, which all draw as cutouts though nearly all are solid.
    /// </summary>
    public readonly record struct RayMeshSet(IReadOnlyList<MeshGroup> Groups, Matrix4x4 World, Func<MeshGroup, bool>? IsDrawn = null, bool SolidCutouts = false)
    {
        /// <summary>Whether the group stops a ray.</summary>
        internal bool Blocks(MeshGroup group) =>
            !group.IsWater && !group.IsBlend && (SolidCutouts || !group.IsAlphaTested) && (IsDrawn == null || IsDrawn(group));
    }

    /// <summary>
    /// What can hide a light's glow (#1575), for casting many glows' rays against it: the opaque groups of the mesh sets
    /// drawn and the bodies of the characters standing by. Its lists are rented (a zone has up to 12,000 groups, and casts
    /// follow the camera), so whoever makes one disposes it, on the same thread; that disposes the bodies too.
    /// </summary>
    public sealed class GlowRayScene : IDisposable
    {
        /// <summary>
        /// The radius of the disc <see cref="VisibleShare"/> looks at, over the light's size. Measured with the size (1.0)
        /// within which nothing hides the light: a Western Adoulin lamp passing behind a pillar, beside retail (#1575).
        /// </summary>
        public const float LightDiscScale = 1.5f;

        /// <summary>How many points of the disc are looked at (chosen).</summary>
        private const int LightDiscRays = 24;

        private readonly MeshGroup[] _groups;
        private readonly List<(Matrix4x4 World, Matrix4x4 ToLocal, int Start, int End)> _sets;
        private readonly IReadOnlyList<PosedBody> _bodies;
        private bool _disposed;

        public GlowRayScene(IReadOnlyList<RayMeshSet> meshes, IReadOnlyList<PosedBody>? bodies = null)
        {
            _bodies = bodies ?? Array.Empty<PosedBody>();
            _sets = new(meshes.Count);
            int most = 0;
            for (int m = 0; m < meshes.Count; m++) most += meshes[m].Groups.Count;
            _groups = ArrayPool<MeshGroup>.Shared.Rent(most);
            int count = 0;
            for (int m = 0; m < meshes.Count; m++)
            {
                var set = meshes[m];
                if (!Matrix4x4.Invert(set.World, out var toLocal)) continue;
                int start = count;
                for (int g = 0; g < set.Groups.Count; g++)
                {
                    if (set.Blocks(set.Groups[g])) _groups[count++] = set.Groups[g];
                }
                if (count > start) _sets.Add((set.World, toLocal, start, count));
            }
        }

        /// <summary>
        /// The share (0 to 1) of a light of <paramref name="size"/> yalms at <paramref name="source"/> that is seen from
        /// <paramref name="eye"/>: rays to points spread evenly over the disc facing the eye (<paramref name="right"/>,
        /// <paramref name="up"/>; <see cref="LightDiscScale"/>), which nothing within <paramref name="size"/> of it stops, so
        /// a lamp's own frame hides only a small light (#1575). Of the meshes only the opaque pass hides it: water, blended
        /// and cutout ones (foliage, grates) let it through, and so do the backs of single-sided ones, which are not drawn.
        /// Up to milliseconds in a big zone, so not for the render thread.
        /// </summary>
        public float VisibleShare(Vector3 eye, Vector3 source, Vector3 right, Vector3 up, float size)
        {
            // Each ray runs from the eye (0) to its point of the disc (1).
            Vector3 toSource = source - eye;
            float reach = 1.0f - size / toSource.Length();
            if (!(reach > 0.0f)) return 1.0f;

            float radius = size * LightDiscScale;
            Span<Vector3> rays = stackalloc Vector3[LightDiscRays];
            for (int i = 0; i < rays.Length; i++)
            {
                // A sunflower spiral: the golden angle between points, each covering the same area.
                (float sin, float cos) = MathF.SinCos(i * 2.3999632f);
                rays[i] = toSource + (right * cos + up * sin) * (radius * MathF.Sqrt((i + 0.5f) / rays.Length));
            }
            int open = rays.Length;
            for (int b = 0; b < _bodies.Count && open > 0; b++) open = _bodies[b].CloseRays(rays, open, eye, toSource, radius, reach);

            Span<Vector3> local = stackalloc Vector3[LightDiscRays];
            for (int m = 0; m < _sets.Count && open > 0; m++)
            {
                var (world, toLocal, start, end) = _sets[m];
                Vector3 origin = Vector3.Transform(eye, toLocal);
                for (int i = 0; i < open; i++) local[i] = Vector3.TransformNormal(rays[i], toLocal);
                int left = CloseRays(_groups.AsSpan(start, end - start), local, open, origin, Vector3.TransformNormal(toSource, toLocal), radius, reach);
                if (left == open) continue;
                open = left;
                for (int i = 0; i < open; i++) rays[i] = Vector3.TransformNormal(local[i], world);
            }
            return open / (float)LightDiscRays;
        }

        /// <summary>Closes the rays one mesh set stops, in the set's own frame.</summary>
        private static int CloseRays(ReadOnlySpan<MeshGroup> groups, Span<Vector3> rays, int open, Vector3 eye, Vector3 along, float radius, float reach)
        {
            var inverse = new Vector3(1.0f / along.X, 1.0f / along.Y, 1.0f / along.Z);
            var margin = new Vector3(radius);
            for (int g = 0; g < groups.Length && open > 0; g++)
            {
                var group = groups[g];
                if (!ZoneRaycaster.RayHitsBox(eye, inverse, group.MinBounds - margin, group.MaxBounds + margin, reach)) continue;

                var vertices = group.Vertices;
                var indices = group.Indices;
                if (vertices.Length > 0 && indices.Length > 0)
                {
                    for (int i = 0; i + 2 < indices.Length && open > 0; i += 3)
                    {
                        open = ZoneRaycaster.CloseRays(rays, open, eye, vertices[indices[i]].Position, vertices[indices[i + 1]].Position, vertices[indices[i + 2]].Position, reach, group.NoCull);
                    }
                }
                else if (group.RayPositions is { } positions && group.RayIndices is { } rayIndices)
                {
                    for (int i = 0; i + 2 < rayIndices.Length && open > 0; i += 3)
                    {
                        open = ZoneRaycaster.CloseRays(rays, open, eye, positions[rayIndices[i]], positions[rayIndices[i + 1]], positions[rayIndices[i + 2]], reach, group.NoCull);
                    }
                }
            }
            return open;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            // Cleared: the pool must not keep a zone's meshes alive.
            ArrayPool<MeshGroup>.Shared.Return(_groups, clearArray: true);
            for (int b = 0; b < _bodies.Count; b++) _bodies[b].Dispose();
        }
    }
}
