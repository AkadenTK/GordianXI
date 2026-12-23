// src/Gordian.Engine/Audio/LiftSounds.cs
using System;
using System.Collections.Generic;
using System.Numerics;
using Gordian.Core.Resources.Containers;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.World;
using Gordian.Core.World.Collision;

namespace Gordian.Engine.Audio
{
    /// <summary>One sound of a lift's move routine, started as the car leaves (#1241).</summary>
    /// <param name="SoundId">The <c>.spw</c> id.</param>
    /// <param name="Position">Where its generator starts (internal space), or null for a sound command, heard at the lift's entity.</param>
    /// <param name="Velocity">How far a generator's sound travels per 60 Hz frame: Metalworks' go along with the car.</param>
    /// <param name="Near">Full-volume radius.</param>
    /// <param name="Far">Audible range; a sound command's own, 0 when it gives none.</param>
    /// <param name="StopFrame">The frame at which the routine kills the generator, 0 when the file plays to its end.</param>
    /// <param name="LifeFrames">The generator's particle life, over which a killed sound dies away.</param>
    public readonly record struct LiftSound(int SoundId, Vector3? Position, Vector3 Velocity, float Near, float Far, int StopFrame, int LifeFrames = 0)
    {
        private const double FramesPerSecond = 60.0;

        /// <summary>Whether a sound command (op 0x0B) plays it, not a generator.</summary>
        public bool IsCommand => Position == null;

        /// <summary>Seconds after the start at which the sound starts to die away, or null when the file plays to its end.</summary>
        public double? StopSeconds => StopFrame > 0 ? StopFrame / FramesPerSecond : null;

        /// <summary>Where the sound is <paramref name="seconds"/> after its start, for a lift entity at <paramref name="lift"/>.</summary>
        public Vector3 PositionAt(double seconds, Vector3 lift) =>
            Position is { } start ? start + (Velocity * (float)(seconds * FramesPerSecond)) : lift;
    }

    /// <summary>
    /// Reads the sounds of a zone's lifts from their move routines (<see cref="LiftRoutineDecoder"/>): the sound generators
    /// op 0x02 starts (Metalworks 8083 up and 8082 down, a rumble with the stop's clunk at its end; Fort Ghelsba, Pso'Xja,
    /// Palborough Mines) and the sound commands (Davoi's 8054 / 8055). Every one starts with the routine in the five retail
    /// zones with lifts, so their start frames are not kept.
    /// </summary>
    public static class LiftSoundDecoder
    {
        /// <summary>The sounds of each lift's <c>mv01</c> / <c>mv10</c>, by lift id and routine.</summary>
        /// <param name="root">The zone model DAT's tree.</param>
        /// <param name="emitters">The zone's sound generators (<see cref="ZoneSoundEmitterDecoder.Read"/>).</param>
        public static Dictionary<(string LiftId, string Routine), IReadOnlyList<LiftSound>> Read(DatDirectoryNode root, IReadOnlyList<ZoneSoundEmitter> emitters)
        {
            var result = new Dictionary<(string, string), IReadOnlyList<LiftSound>>();
            foreach (DatResourceEntry entry in root.CollectByTypeRecursive(DatSectionType.EffectRoutine))
            {
                DatDirectoryNode lift = entry.Parent;
                if (entry.DatId is not (LiftRoutineDecoder.ToFloor1 or LiftRoutineDecoder.ToFloor0) || !lift.DatId.StartsWith('@') ||
                    SceneRoutine.Decode(entry.Payload.Span, entry.DatId) is not { } routine)
                {
                    continue;
                }

                string directory = ZoneSoundEmitterDecoder.PathOf(lift);
                var sounds = new List<LiftSound>();
                foreach (SceneCommand command in routine.Commands)
                {
                    if (command.Kind != SceneCommandKind.SpawnGenerator) continue;
                    foreach (ZoneSoundEmitter emitter in emitters)
                    {
                        if (emitter.Name != command.Reference || emitter.Directory != directory) continue;
                        sounds.Add(new LiftSound(emitter.SoundId, emitter.Position, emitter.Velocity, emitter.Near, emitter.Far, KillFrame(routine, emitter.Name), emitter.LifeFrames));
                        break;
                    }
                }

                // Palborough Mines' routines name one sound both ways; retail plays the generator's alone (one copy, panned to
                // the generator's side; retail client on local LSB, 2026-12-22).
                foreach (SceneCommand command in routine.Commands)
                {
                    if (command.Kind == SceneCommandKind.Sound &&
                        lift.SearchLocalAndParents(command.Reference, DatSectionType.SoundEffectPointer) is { } pointer &&
                        SoundEffectPointer.TryDecode(pointer.Payload.Span, out int soundId) && !sounds.Exists(s => s.SoundId == soundId))
                    {
                        sounds.Add(new LiftSound(soundId, null, Vector3.Zero, 0f, command.Range, 0));
                    }
                }

                if (sounds.Count > 0) result.TryAdd((lift.DatId, entry.DatId), sounds);
            }

            return result;
        }

        private static int KillFrame(SceneRoutine routine, string generator)
        {
            foreach (SceneCommand command in routine.Commands)
            {
                if (command.Kind == SceneCommandKind.KillGenerator && command.Reference == generator) return command.StartFrame;
            }

            return 0;
        }
    }

    /// <summary>
    /// Finds the lifts that set off since the last update: an elevator entity whose new leg was seen arriving within the last
    /// <see cref="LateSeconds"/>. A lift first seen (or seen again), moving or not, starts nothing, nor does a leg found late
    /// (after a stall in the updates; a minimised window still updates its sound).
    /// </summary>
    public sealed class LiftLegTracker
    {
        /// <summary>A lift that set off: its car's id, the routine it plays and its entity.</summary>
        public readonly record struct Leg(string LiftId, string Routine, WorldEntity Elevator);

        /// <summary>A leg that arrived longer ago than this is not played: its sound would run behind the car.
        /// PROVISIONAL: one second, not measured.</summary>
        public const double LateSeconds = 1.0;

        private readonly Dictionary<uint, uint> _legStarts = new();
        private readonly List<WorldEntity> _entities = new();

        /// <summary>
        /// Writes the lifts that set off to <paramref name="into"/> (cleared first). <paramref name="now"/> is the session's
        /// clock (Earth seconds since the Vana'diel epoch), the one a leg's arrival is stamped with.
        /// </summary>
        public void Update(WorldState world, double now, List<Leg> into)
        {
            ArgumentNullException.ThrowIfNull(world);
            ArgumentNullException.ThrowIfNull(into);
            into.Clear();
            if (world.Collision is not { MovingPlatforms.Count: > 0 } collision) return;
            world.GetAllEntities(_entities);
            foreach (WorldEntity entity in _entities)
            {
                if (entity.Type != EntityType.Elevator || !entity.IsSpawned || entity.TransportId.Length == 0) continue;
                bool seen = _legStarts.TryGetValue(entity.ServerId, out uint last);
                uint start = entity.TransportStartSeconds;
                _legStarts[entity.ServerId] = start;
                if (!seen || last == start || entity.TransportObservedSeconds <= 0.0 ||
                    now - entity.TransportObservedSeconds > LateSeconds || MovingPlatforms.RoutineOf(entity) is not { } routine ||
                    MovingPlatforms.PlatformOf(collision.MovingPlatforms, entity) is not { } platform) continue;
                into.Add(new Leg(platform.Id, routine, entity));
            }

            _entities.Clear();
        }

        /// <summary>Forgets every lift (another zone or character).</summary>
        public void Clear() => _legStarts.Clear();
    }
}
