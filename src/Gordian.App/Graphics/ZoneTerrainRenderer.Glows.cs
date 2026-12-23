// src/Gordian.App/Graphics/ZoneTerrainRenderer.Glows.cs
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Gordian.Core.Resources.Graphics;
using Gordian.Engine.Graphics;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// How much of each light's source the eye sees, for its glow (<see cref="WeatherSkyLayer.GlowSourceSize"/>, #1575):
    /// rays against the zone's opaque meshes, standing in for the client's occlusion query. They are cast off the render
    /// thread, so a glow follows the camera a few frames late.
    /// </summary>
    public sealed partial class ZoneTerrainRenderer
    {
        /// <summary>The visible share of each glow's source, by its emitter (or, for a static glow, its layer).</summary>
        private readonly Dictionary<object, float> _glowVisibility = new(ReferenceEqualityComparer.Instance);

        /// <summary>The glows drawn, or held back, since the last cast began.</summary>
        private readonly Dictionary<object, (Vector3 Source, float Size)> _glowsWanted = new(ReferenceEqualityComparer.Instance);

        private Task<List<(object Glow, float Seen)>>? _glowCast;
        private Vector3 _glowCastEye;

        /// <summary>Takes a finished cast's results and starts the next for the glows met since, once the eye has moved or one is new.</summary>
        private void UpdateGlowVisibility(ViewportCamera camera)
        {
            if (_glowCast is { IsCompleted: false }) return;
            if (_glowCast is { IsCompletedSuccessfully: true } done)
            {
                foreach (var (glow, seen) in done.Result) _glowVisibility[glow] = seen;
            }
            _glowCast = null;
            if (_glowsWanted.Count == 0 || LoadedZone is not { } zone) return;

            bool moved = Vector3.DistanceSquared(_glowCastEye, camera.Position) > 0.0025f;
            var batch = new List<(object Glow, Vector3 Source, float Size)>();
            foreach (var (glow, (source, size)) in _glowsWanted)
            {
                if (moved || !_glowVisibility.ContainsKey(glow)) batch.Add((glow, source, size));
            }
            _glowsWanted.Clear();
            if (batch.Count == 0) return;

            Vector3 eye = _glowCastEye = camera.Position, right = camera.Right, up = camera.Up;
            _glowCast = Task.Run(() => batch.ConvertAll(g => (g.Glow, ZoneRaycaster.VisibleShare(zone, eye, g.Source, right, up, g.Size))));
        }

        /// <summary>The share (0 to 1) of the light at <paramref name="source"/> the camera sees; 0 until its first cast is in.</summary>
        private float GlowVisibility(object glow, Vector3 source, float sourceSize)
        {
            _glowsWanted[glow] = (source, sourceSize);
            return _glowVisibility.GetValueOrDefault(glow);
        }

        private void ClearGlowVisibility()
        {
            _glowVisibility.Clear();
            _glowsWanted.Clear();
            _glowCast = null;
        }
    }
}
