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
        private readonly GlowSights _glowSights = new();

        private Task<(List<GlowSights.Cast> Casts, float[] Seen, Vector3 Eye, long Time)>? _glowCast;

        /// <summary>Whether a failed cast was logged in this zone.</summary>
        private bool _glowCastFailed;

        /// <summary>Takes a finished cast's results and starts the next for the glows met since that need one.</summary>
        private void UpdateGlowVisibility(ViewportCamera camera)
        {
            if (_glowCast is { IsCompleted: false }) return;
            if (_glowCast is { IsCompletedSuccessfully: true } done)
            {
                var (made, seen, from, time) = done.Result;
                for (int i = 0; i < made.Count; i++) _glowSights.Take(made[i], seen[i], from, time);
            }
            if (_glowCast is { IsFaulted: true } failed && !_glowCastFailed)
            {
                _glowCastFailed = true;
                GordianLog.Warn(LogCategories.Graphics, "Light glows: finding what hides them failed; they keep their last strength. " + failed.Exception.GetBaseException());
            }
            _glowCast = null;
            if (LoadedZone is not { } zone) return;

            Vector3 eye = camera.Position, right = camera.Right, up = camera.Up;
            long now = Stopwatch.GetTimestamp();
            var casts = _glowSights.NextCasts(eye, now);
            if (casts.Count == 0) return;

            var meshes = GlowOccluders(zone);
            _glowCast = Task.Run(() =>
            {
                var blocking = meshes.ConvertAll(set => set.Blocking());
                var shares = new float[casts.Count];
                for (int i = 0; i < shares.Length; i++) shares[i] = ZoneRaycaster.VisibleShare(blocking, eye, casts[i].Source, right, up, casts[i].Size);
                return (casts, shares, eye, now);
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

        private void ClearGlowVisibility()
        {
            _glowSights.Clear();
            _glowCast = null;
            _glowCastFailed = false;
        }
    }
}
