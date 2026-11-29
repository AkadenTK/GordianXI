// src/Gordian.App/Graphics/EntityFadeIn.cs
using System;
using System.Collections.Generic;
using Gordian.Core.Resources.Models;
using Gordian.Core.World;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// Fades an entity in when the renderer first draws a model for it (#575): a player, NPC or monster coming into range,
    /// and the new look after a gear or model change. Retail ramps the body's opacity linearly over 16 of its 30 fps
    /// frames, whatever the distance and whether anyone is moving, so it is timed, not tied to the draw-range edge
    /// (capture-retail with the Ashita rig on local LandSandBoat, 2026-11-29: a player teleported in at 15 and 37 yalms
    /// and walked into while running, the Savanna Rarab, the A.M.A.N. Liaison, another player's and the observer's own
    /// gear change; <c>docs/world/entities-and-animation.md</c>). Retail's ramp reaches about 60 % before it snaps to
    /// opaque; GordianXI runs it on to opaque over the same time (the maintainer's choice). The name plate and the shadow
    /// are not faded: they appear with the first faded frame, as on retail. A blur aura waits for the end of the fade.
    /// <para>
    /// A model first drawn without a fade (under the loading screen, after a character switch or the lobby, for an event's actor,
    /// rebuilt from new files after a VFS reload) is simply recorded as shown. An entity that leaves the drawn list is
    /// forgotten, so it fades in again when it comes back.
    /// </para>
    /// </summary>
    public sealed class EntityFadeIn
    {
        /// <summary>One frame of the retail client, which draws at 30 fps.</summary>
        public const double RetailFrameSeconds = 1.0 / 30.0;

        /// <summary>
        /// How long the fade takes from the first faded frame to opaque: 16 retail frames (0.53 s). Measured 0.50-0.535 s
        /// from the first see-through frame to the snap to opaque in seven captures (2026-11-29, see the class summary).
        /// </summary>
        public const double FadeSeconds = 16 * RetailFrameSeconds;

        // A model drawn for an entity: which one, from which resource cache generation, and when its fade started
        // (negative infinity: shown without a fade).
        private readonly record struct Shown(EntityModel Model, int Generation, double FadeStart);

        /// <summary>Longest fade-ins are held off (<see cref="HoldOff"/>) while models are still being built.</summary>
        public const double HoldSeconds = 3.0;

        private readonly Dictionary<uint, Shown> _shown = new();
        private readonly HashSet<uint> _present = new();
        // Until when fade-ins are held off (seconds; 0: not held).
        private double _holdUntil;

        /// <summary>
        /// Holds fade-ins off from <paramref name="nowSeconds"/> until a frame has every model built (<see cref="EndFrame"/>),
        /// at most <see cref="HoldSeconds"/>: the view started drawing another world, whose entities are simply there.
        /// </summary>
        public void HoldOff(double nowSeconds) => _holdUntil = nowSeconds + HoldSeconds;

        /// <summary>Whether fade-ins are held off now (<see cref="HoldOff"/>).</summary>
        public bool IsHeldOff(double nowSeconds) => _holdUntil > nowSeconds;

        /// <summary>
        /// Ends the hold after a frame in which no model was still being built. Returns true when it ended at its time limit
        /// instead, with models still pending.
        /// </summary>
        public bool EndFrame(bool modelsPending, double nowSeconds)
        {
            if (_holdUntil == 0) return false;
            bool timedOut = _holdUntil <= nowSeconds;
            if (!modelsPending || timedOut) _holdUntil = 0;
            return timedOut && modelsPending;
        }

        /// <summary>
        /// The opacity (0-1) to draw the entity with now that it is drawn with <paramref name="model"/>. A model not drawn
        /// for the entity before starts a fade when <paramref name="fade"/> is set; its first frame is already one retail
        /// frame in, so it never draws an invisible frame. A model rebuilt from a new resource cache generation for an
        /// entity already shown is the same look and does not fade.
        /// </summary>
        public float Opacity(uint serverId, EntityModel model, int generation, bool fade, double nowSeconds)
        {
            ArgumentNullException.ThrowIfNull(model);
            bool known = _shown.TryGetValue(serverId, out var shown);
            if (!known || !ReferenceEquals(shown.Model, model))
            {
                bool rebuilt = known && shown.Generation != generation;
                shown = new Shown(model, generation, fade && !rebuilt ? nowSeconds - RetailFrameSeconds : double.NegativeInfinity);
                _shown[serverId] = shown;
            }
            return Sample(shown.FadeStart, nowSeconds);
        }

        /// <summary>Whether the entity is part way through its fade (drawn with the see-through entities, after the others).</summary>
        public bool IsFading(uint serverId, double nowSeconds) =>
            _shown.TryGetValue(serverId, out var shown) && Sample(shown.FadeStart, nowSeconds) < 1f;

        /// <summary>Forgets every entity not spawned in <paramref name="entities"/>: one coming back fades in again.</summary>
        public void Retain(IEnumerable<WorldEntity> entities)
        {
            ArgumentNullException.ThrowIfNull(entities);
            _present.Clear();
            foreach (var entity in entities)
            {
                if (entity.IsSpawned) _present.Add(entity.ServerId);
            }
            foreach (uint serverId in _shown.Keys)
            {
                if (!_present.Contains(serverId)) _shown.Remove(serverId);
            }
        }

        private static float Sample(double fadeStart, double nowSeconds) =>
            (float)Math.Clamp((nowSeconds - fadeStart) / FadeSeconds, 0.0, 1.0);
    }
}
