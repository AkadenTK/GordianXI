// src/Gordian.Core/World/Collision/CollisionSettings.cs
using System;
using System.Numerics;
using Gordian.Core.Config;

namespace Gordian.Core.World.Collision
{
    /// <summary>
    /// The kinds of collision local movement obeys.
    /// </summary>
    [Flags]
    public enum CollisionLayers
    {
        None = 0,

        /// <summary>Follow the floor: climb steps and slopes, drop off ledges.</summary>
        Ground = 1 << 0,

        /// <summary>Stop at walls and slide along them.</summary>
        Walls = 1 << 1,

        /// <summary>Be blocked by NPCs and monsters.</summary>
        Entities = 1 << 2,

        All = Ground | Walls | Entities,
    }

    /// <summary>
    /// A session's collision toggles. The player may turn layers off (e.g. entity collision, as Windower's JA0Wait does,
    /// or walls to walk through them), but a layer the server's <see cref="FeatureRestrictions"/> protects stays on.
    /// </summary>
    public sealed class CollisionSettings
    {
        /// <summary>
        /// The layers the player has asked for; <see cref="GetEffective"/> applies the server policy on top.
        /// </summary>
        public CollisionLayers Requested { get; set; } = CollisionLayers.All;

        /// <summary>
        /// Layers that cannot be turned off under the given restrictions.
        /// </summary>
        public static CollisionLayers GetLocked(SessionProfile? profile)
        {
            var locked = CollisionLayers.None;
            if (profile == null) return locked;
            if (profile.IsRestricted(FeatureRestrictions.WallCollisionOverride)) locked |= CollisionLayers.Ground | CollisionLayers.Walls;
            if (profile.IsRestricted(FeatureRestrictions.EntityCollisionOverride)) locked |= CollisionLayers.Entities;
            return locked;
        }

        /// <summary>
        /// The layers in force: the requested ones plus any the server forbids turning off.
        /// </summary>
        public CollisionLayers GetEffective(SessionProfile? profile) => Requested | GetLocked(profile);

        /// <summary>
        /// The steepest floor, in degrees, the local player walks up or stands on, whatever its terrain: a steeper face stops a
        /// climb and is slid off (#1521). Retail on LandSandBoat (2026-12-21), put down on lone faces in Valkurm Dunes, stays on
        /// 42.4 (Stone), 42.6 (Grass), 43.9 (DeepWater), 44.6 (Sand) and 44.8 degrees (Stone), and slides off Stone faces of 45.0,
        /// 45.1, 45.3, 45.5 and 45.8 and every steeper one tried on all four, up to 79 degrees. It is stopped at the foot of 50 and
        /// 53 degree grass and of Bastok Mines' 45-degree flight at server (-38.5, -7.6, -112), and slides off that flight.
        /// </summary>
        public const float MaxSlopeDegrees = 44.9f;

        private static readonly float MinStandingUp = MathF.Cos(MaxSlopeDegrees * (MathF.PI / 180.0f));

        /// <summary>
        /// Whether a floor with this unit normal (internal space, -Y up) is steeper than <see cref="MaxSlopeDegrees"/>.
        /// </summary>
        public static bool IsTooSteep(Vector3 normal) => -normal.Y < MinStandingUp;

        /// <summary>
        /// Parses a layer name used by the <c>/collision</c> command.
        /// </summary>
        public static bool TryParseLayer(string name, out CollisionLayers layer)
        {
            layer = name.Trim().ToLowerInvariant() switch
            {
                "ground" or "floor" => CollisionLayers.Ground,
                "walls" or "wall" => CollisionLayers.Walls,
                "entities" or "entity" or "mobs" or "npcs" => CollisionLayers.Entities,
                "all" => CollisionLayers.All,
                _ => CollisionLayers.None,
            };
            return layer != CollisionLayers.None;
        }
    }
}
