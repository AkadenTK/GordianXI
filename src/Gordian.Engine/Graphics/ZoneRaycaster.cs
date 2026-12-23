// src/Gordian.Engine/Graphics/ZoneRaycaster.cs
using System;
using System.Collections.Generic;
using System.Numerics;
using Gordian.Core.Resources.Models;

namespace Gordian.Engine.Graphics
{
    /// <summary>
    /// Meshes a ray is tested against (<see cref="ZoneRaycaster.VisibleShare"/>), drawn with <paramref name="World"/>, a turn
    /// and a move; <paramref name="IsDrawn"/> leaves out the groups not drawn now. Called off the render thread.
    /// <paramref name="SolidCutouts"/> is for doors, which all draw as cutouts though nearly all are solid.
    /// </summary>
    public readonly record struct RayMeshSet(IReadOnlyList<MeshGroup> Groups, Matrix4x4 World, Func<MeshGroup, bool>? IsDrawn = null, bool SolidCutouts = false)
    {
        /// <summary>Whether the group stops a ray.</summary>
        internal bool Blocks(MeshGroup group) =>
            !group.IsWater && !group.IsBlend && (SolidCutouts || !group.IsAlphaTested) && (IsDrawn == null || IsDrawn(group));

        /// <summary>The set with only the groups that stop a ray, for casting many against it.</summary>
        public RayMeshSet Blocking()
        {
            var blocking = new List<MeshGroup>();
            foreach (var group in Groups)
            {
                if (Blocks(group)) blocking.Add(group);
            }
            return this with { Groups = blocking, IsDrawn = null };
        }
    }

    /// <summary>
    /// Ray queries against a zone's opaque world geometry (display space), e.g. whether terrain hides the sun.
    /// </summary>
    public static class ZoneRaycaster
    {
        /// <summary>
        /// Returns true if a ray from <paramref name="origin"/> along the normalized <paramref name="direction"/> hits
        /// any solid zone triangle within <paramref name="maxDistance"/>. Water and blended decal surfaces never occlude.
        /// </summary>
        public static bool IsOccluded(ZoneGeometry zone, Vector3 origin, Vector3 direction, float maxDistance)
        {
            var inverseDirection = new Vector3(1.0f / direction.X, 1.0f / direction.Y, 1.0f / direction.Z);
            var groups = zone.MeshGroups;
            for (int g = 0; g < groups.Count; g++)
            {
                var group = groups[g];
                if (group.IsWater || group.IsBlend) continue;
                if (!RayHitsBox(origin, inverseDirection, group.MinBounds, group.MaxBounds, maxDistance)) continue;

                var vertices = group.Vertices;
                var indices = group.Indices;
                if (vertices.Length > 0 && indices.Length > 0)
                {
                    for (int i = 0; i + 2 < indices.Length; i += 3)
                    {
                        if (RayHitsTriangle(origin, direction, vertices[indices[i]].Position, vertices[indices[i + 1]].Position,
                                            vertices[indices[i + 2]].Position, maxDistance))
                        {
                            return true;
                        }
                    }
                }
                else if (group.RayPositions is { } positions && group.RayIndices is { } rayIndices)
                {
                    // The zone is on the GPU and its CPU meshes were released (#576): the positions kept for ray queries.
                    for (int i = 0; i + 2 < rayIndices.Length; i += 3)
                    {
                        if (RayHitsTriangle(origin, direction, positions[rayIndices[i]], positions[rayIndices[i + 1]], positions[rayIndices[i + 2]], maxDistance))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// The radius of the disc <see cref="VisibleShare"/> looks at, over the light's size. Measured with the size (1.0)
        /// within which nothing hides the light: a Western Adoulin lamp passing behind a pillar, beside retail (#1575).
        /// </summary>
        public const float LightDiscScale = 1.5f;

        /// <summary>How many points of the disc are looked at (chosen).</summary>
        private const int LightDiscRays = 24;

        /// <summary>
        /// The share (0 to 1) of a light of <paramref name="size"/> yalms at <paramref name="source"/> that is seen from
        /// <paramref name="eye"/> past <paramref name="meshes"/>: rays to points spread evenly over the disc facing the eye
        /// (<paramref name="right"/>, <paramref name="up"/>; <see cref="LightDiscScale"/>), which meshes within
        /// <paramref name="size"/> of it don't stop, so a lamp's own frame hides only a small light (#1575). Only meshes of
        /// the opaque pass hide it: water, blended and cutout ones (foliage, grates) let it through, and so do the backs of
        /// single-sided ones, which are not drawn. Up to milliseconds in a big zone, so not for the render thread.
        /// </summary>
        public static float VisibleShare(IReadOnlyList<RayMeshSet> meshes, Vector3 eye, Vector3 source, Vector3 right, Vector3 up, float size)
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
            Span<Vector3> local = stackalloc Vector3[LightDiscRays];
            int open = rays.Length;
            for (int m = 0; m < meshes.Count && open > 0; m++)
            {
                var set = meshes[m];
                if (!Matrix4x4.Invert(set.World, out var toLocal)) continue;
                Vector3 origin = Vector3.Transform(eye, toLocal);
                for (int i = 0; i < open; i++) local[i] = Vector3.TransformNormal(rays[i], toLocal);
                int left = CloseRays(set, local, open, origin, Vector3.TransformNormal(toSource, toLocal), radius, reach);
                if (left == open) continue;
                open = left;
                for (int i = 0; i < open; i++) rays[i] = Vector3.TransformNormal(local[i], set.World);
            }
            return open / (float)LightDiscRays;
        }

        /// <summary>Closes the rays one mesh set stops, in the set's own frame.</summary>
        private static int CloseRays(RayMeshSet set, Span<Vector3> rays, int open, Vector3 eye, Vector3 along, float radius, float reach)
        {
            var inverse = new Vector3(1.0f / along.X, 1.0f / along.Y, 1.0f / along.Z);
            var margin = new Vector3(radius);
            var groups = set.Groups;
            for (int g = 0; g < groups.Count && open > 0; g++)
            {
                var group = groups[g];
                if (!RayHitsBox(eye, inverse, group.MinBounds - margin, group.MaxBounds + margin, reach) || !set.Blocks(group)) continue;

                var vertices = group.Vertices;
                var indices = group.Indices;
                if (vertices.Length > 0 && indices.Length > 0)
                {
                    for (int i = 0; i + 2 < indices.Length && open > 0; i += 3)
                    {
                        open = CloseRays(rays, open, eye, vertices[indices[i]].Position, vertices[indices[i + 1]].Position, vertices[indices[i + 2]].Position, reach, group.NoCull);
                    }
                }
                else if (group.RayPositions is { } positions && group.RayIndices is { } rayIndices)
                {
                    for (int i = 0; i + 2 < rayIndices.Length && open > 0; i += 3)
                    {
                        open = CloseRays(rays, open, eye, positions[rayIndices[i]], positions[rayIndices[i + 1]], positions[rayIndices[i + 2]], reach, group.NoCull);
                    }
                }
            }
            return open;
        }

        /// <summary>
        /// Moves the rays the triangle stops behind the first <paramref name="open"/> ones and returns how many are left. Zone
        /// triangles wind with their normal opposite (b - a) x (c - a), so a ray along the cross product meets the front.
        /// </summary>
        private static int CloseRays(Span<Vector3> rays, int open, Vector3 origin, Vector3 a, Vector3 b, Vector3 c, float reach, bool noCull)
        {
            for (int i = open - 1; i >= 0; i--)
            {
                if (!RayHitsTriangle(origin, rays[i], a, b, c, reach)) continue;
                if (!noCull && Vector3.Dot(rays[i], Vector3.Cross(b - a, c - a)) <= 0.0f) continue;
                (rays[i], rays[open - 1]) = (rays[open - 1], rays[i]);
                open--;
            }
            return open;
        }

        /// <summary>
        /// Finds the solid mesh group whose surface lies nearest straight below <paramref name="origin"/> (display space,
        /// +Y up) within <paramref name="maxDistance"/>, or null when there is none (e.g. over open water).
        /// </summary>
        public static MeshGroup? FindFloor(ZoneGeometry zone, Vector3 origin, float maxDistance)
        {
            var down = -Vector3.UnitY;
            MeshGroup? floor = null;
            float nearest = maxDistance;
            var groups = zone.MeshGroups;
            for (int g = 0; g < groups.Count; g++)
            {
                var group = groups[g];
                if (group.IsWater || group.IsBlend) continue;
                if (origin.X < group.MinBounds.X || origin.X > group.MaxBounds.X ||
                    origin.Z < group.MinBounds.Z || origin.Z > group.MaxBounds.Z ||
                    group.MinBounds.Y > origin.Y || group.MaxBounds.Y < origin.Y - nearest) continue;

                var vertices = group.Vertices;
                var indices = group.Indices;
                if (vertices.Length > 0 && indices.Length > 0)
                {
                    for (int i = 0; i + 2 < indices.Length; i += 3)
                    {
                        float t = RayTriangleDistance(origin, down, vertices[indices[i]].Position, vertices[indices[i + 1]].Position,
                                                      vertices[indices[i + 2]].Position);
                        if (t > 1e-3f && t < nearest)
                        {
                            nearest = t;
                            floor = group;
                        }
                    }
                }
                else if (group.RayPositions is { } positions && group.RayIndices is { } rayIndices)
                {
                    // Released CPU meshes (#576): the positions kept for ray queries.
                    for (int i = 0; i + 2 < rayIndices.Length; i += 3)
                    {
                        float t = RayTriangleDistance(origin, down, positions[rayIndices[i]], positions[rayIndices[i + 1]], positions[rayIndices[i + 2]]);
                        if (t > 1e-3f && t < nearest)
                        {
                            nearest = t;
                            floor = group;
                        }
                    }
                }
            }
            return floor;
        }

        private static bool RayHitsBox(Vector3 origin, Vector3 inverseDirection, Vector3 min, Vector3 max, float maxDistance)
        {
            Vector3 t0 = (min - origin) * inverseDirection;
            Vector3 t1 = (max - origin) * inverseDirection;
            Vector3 near = Vector3.Min(t0, t1);
            Vector3 far = Vector3.Max(t0, t1);
            float enter = MathF.Max(MathF.Max(near.X, near.Y), near.Z);
            float exit = MathF.Min(MathF.Min(far.X, far.Y), far.Z);
            return exit >= MathF.Max(enter, 0.0f) && enter <= maxDistance;
        }

        private static bool RayHitsTriangle(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c, float maxDistance)
        {
            float t = RayTriangleDistance(origin, direction, a, b, c);
            return t > 1e-3f && t <= maxDistance;
        }

        /// <summary>
        /// Distance along the ray to the triangle (Möller–Trumbore, either side), or -1 on a miss.
        /// </summary>
        private static float RayTriangleDistance(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 edge1 = b - a;
            Vector3 edge2 = c - a;
            Vector3 p = Vector3.Cross(direction, edge2);
            float determinant = Vector3.Dot(edge1, p);
            if (MathF.Abs(determinant) < 1e-8f) return -1.0f;

            float inverse = 1.0f / determinant;
            Vector3 s = origin - a;
            float u = Vector3.Dot(s, p) * inverse;
            if (u < 0.0f || u > 1.0f) return -1.0f;

            Vector3 q = Vector3.Cross(s, edge1);
            float v = Vector3.Dot(direction, q) * inverse;
            if (v < 0.0f || u + v > 1.0f) return -1.0f;

            return Vector3.Dot(edge2, q) * inverse;
        }
    }
}
