// src/Gordian.App/Graphics/ZoneTerrainRenderer.Glows.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Threading.Tasks;
using Gordian.Core.Diagnostics;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Engine.Graphics;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// How much of each light's source the eye sees, for its glow (<see cref="WeatherSkyLayer.GlowSourceSize"/>, #1575):
    /// rays against the opaque meshes drawn (the zone, shown interiors, doors, lifts and a voyage's vessel), standing in for
    /// the client's occlusion query. They are cast off the render thread, so a glow follows the camera a few frames late.
    /// </summary>
    public sealed partial class ZoneTerrainRenderer
    {
        /// <summary>A glow's last cast: the share of its source seen, from where, and when (<see cref="Stopwatch"/> ticks).</summary>
        internal readonly record struct GlowSight(float Seen, Vector3 Eye, Vector3 Source, long Time);

        /// <summary>How far (yalms, chosen) the eye or a light moves before its glow's rays are cast again.</summary>
        internal const float GlowRecastDistance = 0.05f;

        /// <summary>How old (seconds, chosen) a cast gets with nothing moved: a door or lift may have.</summary>
        internal const double GlowRecastSeconds = 0.25;

        /// <summary>The last cast of each glow, by its emitter (or, for a static glow, its layer).</summary>
        private readonly Dictionary<object, GlowSight> _glowSights = new(ReferenceEqualityComparer.Instance);

        /// <summary>The glows drawn, or held back, since the last cast began.</summary>
        private readonly Dictionary<object, (Vector3 Source, float Size)> _glowsWanted = new(ReferenceEqualityComparer.Instance);

        private Task<List<(object Glow, GlowSight Sight)>>? _glowCast;

        /// <summary>Whether a failed cast was logged in this zone.</summary>
        private bool _glowCastFailed;

        /// <summary>Whether a glow's rays must be cast again for this eye and source.</summary>
        internal static bool NeedsGlowCast(in GlowSight last, Vector3 eye, Vector3 source, long now) =>
            Vector3.DistanceSquared(last.Eye, eye) > GlowRecastDistance * GlowRecastDistance
            || Vector3.DistanceSquared(last.Source, source) > GlowRecastDistance * GlowRecastDistance
            || Stopwatch.GetElapsedTime(last.Time, now).TotalSeconds > GlowRecastSeconds;

        /// <summary>Takes a finished cast's results and starts the next for the glows met since that need one.</summary>
        private void UpdateGlowVisibility(ViewportCamera camera)
        {
            if (_glowCast is { IsCompleted: false }) return;
            if (_glowCast is { IsCompletedSuccessfully: true } done)
            {
                foreach (var (glow, sight) in done.Result) _glowSights[glow] = sight;
            }
            if (_glowCast is { IsFaulted: true } failed && !_glowCastFailed)
            {
                _glowCastFailed = true;
                GordianLog.Warn(LogCategories.Graphics, "Light glows: finding what hides them failed; they keep their last strength. " + failed.Exception.GetBaseException());
            }
            _glowCast = null;
            if (_glowsWanted.Count == 0 || LoadedZone is not { } zone) return;

            Vector3 eye = camera.Position, right = camera.Right, up = camera.Up;
            long now = Stopwatch.GetTimestamp();
            var batch = new List<(object Glow, Vector3 Source, float Size)>();
            foreach (var (glow, (source, size)) in _glowsWanted)
            {
                if (!_glowSights.TryGetValue(glow, out var last) || NeedsGlowCast(last, eye, source, now)) batch.Add((glow, source, size));
            }
            _glowsWanted.Clear();
            if (batch.Count == 0) return;

            var meshes = GlowOccluders(zone);
            _glowCast = Task.Run(() =>
            {
                var blocking = meshes.ConvertAll(set => set.Blocking());
                return batch.ConvertAll(g => (g.Glow, new GlowSight(ZoneRaycaster.VisibleShare(blocking, eye, g.Source, right, up, g.Size), eye, g.Source, now)));
            });
        }

        /// <summary>The meshes that can hide a light this frame, each set where it is drawn.</summary>
        private List<RayMeshSet> GlowOccluders(ZoneGeometry zone)
        {
            var scenery = DrawnGroups(_sceneryVisibilityEye);
            var sets = new List<RayMeshSet> { new(zone.MeshGroups, _sceneryTransform, scenery) };
            foreach (int id in _shownSubAreas)
            {
                // Drawn whole: the zone's culling tables list its own placements, not an interior's.
                if (_interiors.TryGetValue(id, out var interior) && interior != null) sets.Add(new(interior.RayGroups, _sceneryTransform));
            }
            foreach (var (platformId, parts) in zone.MovingPlatformGroups)
            {
                sets.Add(new(parts, Matrix4x4.CreateTranslation(PlatformShift(platformId)) * _sceneryTransform, scenery));
            }
            bool voyage = zone.Vessel is { IsVoyage: true };
            var aboard = voyage ? DrawnGroups(_visibilityEye) : scenery;
            if (voyage) sets.Add(new(zone.Vessel!.MeshGroups, Matrix4x4.Identity, aboard));
            double seconds = Gordian.Core.World.SceneClock.Seconds;
            foreach (var (doorId, leaves) in zone.DoorLeaves)
            {
                bool vesselDoor = zone.Vessel?.DoorLeaves.ContainsKey(doorId) == true;
                foreach (var leaf in leaves)
                {
                    var world = DoorLeafWorld(doorId, leaf.Part, leaf.Placement, seconds);
                    sets.Add(new(leaf.Submeshes, vesselDoor ? world : world * _sceneryTransform, vesselDoor ? aboard : scenery, SolidCutouts: true));
                }
            }
            return sets;
        }

        /// <summary>
        /// Whether a mesh group is drawn from <paramref name="eye"/>, as <see cref="PassesZoneVisibility"/> decides it with
        /// this frame's values, for use off the render thread.
        /// </summary>
        private Func<MeshGroup, bool> DrawnGroups(Vector3 eye)
        {
            var hiddenExteriors = new HashSet<int>();
            foreach (int id in _shownSubAreas)
            {
                if (IsInteriorShown(id)) hiddenExteriors.Add(id);
            }
            bool visibility = EnableZoneVisibility;
            float? ceiling = HideSceneryAbove;
            var tables = EnableCullingTables ? LoadedZone?.CullingTables : null;
            int table = _cullingTable;
            float distance = _globalDrawDistance, multiplier = _drawDistanceMultiplier, lodScale = _lodDistanceScale;
            return group =>
            {
                if (group.SubAreaLink != 0 && hiddenExteriors.Contains(group.SubAreaLink)) return false;
                if (group.MinBounds.Y >= ceiling) return false;
                if (group.Visibility.IsUnplaced) return true;
                return visibility
                    ? ZoneVisibility.IsVisible(group.Visibility, eye, tables, table, distance, multiplier, lodScale)
                    : (group.Visibility.Slots & LodSlots.High) != 0;
            };
        }

        /// <summary>The share (0 to 1) of the light at <paramref name="source"/> the camera sees; 0 until its first cast is in.</summary>
        private float GlowVisibility(object glow, Vector3 source, float sourceSize)
        {
            _glowsWanted[glow] = (source, sourceSize);
            return _glowSights.TryGetValue(glow, out var sight) ? sight.Seen : 0.0f;
        }

        private void ClearGlowVisibility()
        {
            _glowSights.Clear();
            _glowsWanted.Clear();
            _glowCast = null;
            _glowCastFailed = false;
        }
    }
}
