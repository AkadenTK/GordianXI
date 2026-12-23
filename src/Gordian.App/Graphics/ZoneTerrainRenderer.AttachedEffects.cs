// src/Gordian.App/Graphics/ZoneTerrainRenderer.AttachedEffects.cs
using System;
using System.Collections.Generic;
using System.Numerics;
using Gordian.Core.Diagnostics;
using Gordian.Engine.Graphics;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Core.World;
using Gordian.Core.World.Collision;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// Zone generators that ride an actor (#232) and doors' own effect routines (#227): a map scheduler, an event's 0x2D
    /// or a door's routine binds each actor-attached emitter it starts to an entity (<see cref="ZoneRoutineActors"/>);
    /// the emitter is simulated in that entity's model space and drawn at it, like a model's own effects
    /// (<see cref="ActorEffectInstance"/>). An actor that is not drawn (an invisible marker) is placed by its
    /// server position and heading; a zone-actor generator on a door rides the door's placement (<see cref="DoorFrameOf"/>).
    /// </summary>
    public sealed partial class ZoneTerrainRenderer
    {
        /// <summary>Where an actor-attached zone emitter is: its entity and, once found this frame, its model frame.</summary>
        private sealed class AttachedBinding
        {
            public uint ServerId;
            public bool Placed;
            public Matrix4x4 ModelToWorld;
            public ActorAnchor? Anchor;
            /// <summary>Where the zone places the door it rides (<see cref="_doorFrames"/>); null to ride the entity.</summary>
            public Matrix4x4? DoorFrame;
        }

        private Dictionary<ZoneParticleEmitter, WeatherSkyLayer> _attachedLayers = new(ReferenceEqualityComparer.Instance);
        /// <summary>Refilled by <c>ZoneDoors.DoorEntities</c> on each update (#724).</summary>
        private readonly Dictionary<string, WorldEntity> _doorScratch = new(StringComparer.Ordinal);
        private Dictionary<ZoneParticleEmitter, AttachedBinding> _attachedBindings = new(ReferenceEqualityComparer.Instance);
        private DoorEffectTrigger? _doorEffects;
        private DoorEmitters _doorEmitters = new();
        /// <summary>The auto-running attached layers under a door directory: that door's own glow.</summary>
        private List<WeatherSkyLayer> _autoDoorLayers = new();
        /// <summary>The frame of each door the zone places, by door id: raw DAT model space to display space.</summary>
        private Dictionary<string, Matrix4x4> _doorFrames = new(StringComparer.Ordinal);
        private Action<ZoneParticleEmitter, ZoneRoutineActors>? _bindAttached;
        private Func<ZoneEmitterTemplate, uint, ZoneParticleEmitter?>? _resolveRoutineEmitter;
        private Action<uint>? _restartDoor;

        /// <summary>Actor-attached zone emitters bound to an entity now (tests and the performance overlay).</summary>
        internal int BoundAttachedEmitters => _attachedBindings.Count;

        /// <summary>
        /// The running emitter for a generator a zone routine names: the zone's, or, for an actor-attached one a door's
        /// routine starts, that door's own (<see cref="DoorEmitters"/>, #1476).
        /// </summary>
        private ZoneParticleEmitter? ResolveRoutineEmitter(ZoneEmitterTemplate template, uint doorServerId)
        {
            if (!_emittersByTemplate.TryGetValue(template, out var shared)) return null;
            if (doorServerId == 0) return shared;
            if (!_attachedLayers.ContainsKey(shared))
            {
                _doorEmitters.AddPlaced(shared, doorServerId);
                return shared;
            }
            return _doorEmitters.Get(template, doorServerId);
        }

        /// <summary>
        /// A zone shown again, or for another character, starts its doors over: each is first seen anew and plays <c>into</c> / <c>intc</c> for the state
        /// it is in now, with its sounds.
        /// </summary>
        private void RestartDoorEffects()
        {
            _doorEffects?.Reset();
            World?.StopDoorSounds();
            _mapRoutines?.EndDoors();
            foreach (var emitter in _doorEmitters.All) Detach(emitter);
            _doorEmitters.Clear();
        }

        /// <summary>
        /// A door whose entity left and is back in range starts over, as <see cref="RestartDoorEffects"/> does all: what never
        /// expires went with the entity and nothing would start it again (the orbs <c>g000</c>-<c>g009</c> of Alzadaal's seals, #1577).
        /// </summary>
        private void RestartDoorEffects(uint doorServerId)
        {
            World?.StopDoorSounds(doorServerId);
            _mapRoutines?.EndDoor(doorServerId);
            _doorEmitters.Clear(doorServerId, Detach);
        }

        private void Detach(ZoneParticleEmitter emitter)
        {
            _attachedLayers.Remove(emitter);
            _attachedBindings.Remove(emitter);
        }

        /// <summary>Binds an emitter a routine started (and its children) to the entity its attach type picks.</summary>
        private void BindAttached(ZoneParticleEmitter emitter, ZoneRoutineActors actors)
        {
            if (!_attachedLayers.TryGetValue(emitter, out var layer)) return;
            Bind(emitter, actors.ActorFor(layer.AttachType), 0);

            void Bind(ZoneParticleEmitter target, uint serverId, int depth)
            {
                if (serverId == 0) _attachedBindings.Remove(target);
                else if (!_attachedBindings.TryGetValue(target, out var binding) || binding.ServerId != serverId)
                {
                    // A new actor: what the emitter left at the old one goes.
                    target.Particles.Clear();
                    _attachedBindings[target] = new AttachedBinding { ServerId = serverId, DoorFrame = DoorFrameOf(layer.AttachType, serverId) };
                }
                if (depth >= 4) return;
                foreach (var child in target.Template.Children.Values)
                {
                    if (target.ChildResolver?.Invoke(child) is { } childEmitter && _attachedLayers.ContainsKey(childEmitter)) Bind(childEmitter, serverId, depth + 1);
                }
            }
        }

        /// <summary>
        /// The frames of the doors a zone places: the ZoneDef placement whose BlockID is the door's id (its first part),
        /// with a mesh or, as Promyvion's <c>id_model</c>, without one.
        /// </summary>
        internal static Dictionary<string, Matrix4x4> DoorFrames(ZoneGeometry zone)
        {
            var frames = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
            foreach (var placement in zone.Placements)
            {
                if (!placement.IsDoorPart || !zone.DoorDirectories.ContainsKey(placement.BlockId)) continue;
                frames.TryAdd(placement.BlockId, ZoneDefDecoder.CreateTrsMatrix(placement.Position, placement.Rotation, Vector3.One) * DisplayFlip);
            }
            return frames;
        }

        /// <summary>
        /// The placement a zone-actor generator rides on a door, null for another attach type or a door the zone does not
        /// place. The zone's actor is the placed object, not the server's entity: with Promyvion-Holla's <c>_0g8</c> moved to
        /// (-38, -1.4, 200) on the server, retail still draws the stream at its placement (-40, 0, 200), and LandSandBoat's own
        /// y of 0.6 would bury the ring in the floor (#1476, 2026-12-22).
        /// </summary>
        private Matrix4x4? DoorFrameOf(ParticleAttachType attachType, uint serverId) =>
            attachType is ParticleAttachType.ZoneActor0xA or ParticleAttachType.ZoneActor0xB or ParticleAttachType.ZoneActor0xC &&
            World != null && World.TryGetByServerId(serverId, out var entity) && entity.Type == EntityType.Door &&
            _doorFrames.TryGetValue(entity.TransportId, out var frame) ? frame : null;

        /// <summary>
        /// Plays a map scheduler (S2C 0x039) or an event's zone scheduler (0x2D / 0x60 sub 2): on a door entity, a door
        /// routine of that door's directory (and <c>open</c> / <c>clos</c> move its leaves, #233); else every routine of
        /// that name in the zone, on the request's actors. False when nothing of that name exists.
        /// </summary>
        private bool PlayMapScheduler(MapSchedulerRequest request)
        {
            if (_mapRoutines == null) return false;
            if (request.Stop) return _mapRoutines.Stop(request.Routine);
            if (World != null && _doorEffects != null && DoorEffectTrigger.IsDoorRoutine(request.Routine) &&
                World.TryGetByServerId(request.CasterServerId, out var caster) && caster.Type == EntityType.Door && caster.TransportId.Length > 0)
            {
                bool played = _doorEffects.Play(caster.TransportId, caster.ServerId, request.Routine, _mapRoutines);
                if (request.Routine is "open" or "clos")
                {
                    double now = Gordian.Core.World.SceneClock.Seconds;
                    _doorAnimator?.SetOpen(caster.TransportId, request.Routine == "open", now);
                    played |= _doorAnimator != null;
                }
                return played;
            }
            return _mapRoutines.Play(request.Routine, new ZoneRoutineActors(request.CasterServerId, request.TargetServerId));
        }

        /// <summary>
        /// Before the zone's routines run: plays doors' routines on a status change, and binds the auto-running
        /// actor-attached generators of a door directory (the door's own glow) to that door's entity.
        /// </summary>
        private void UpdateDoorEffects()
        {
            if (World == null || _mapRoutines == null) return;
            _doorEffects?.Update(World, _mapRoutines, _restartDoor ??= RestartDoorEffects);
            if (_attachedLayers.Count == 0) return;
            Dictionary<string, WorldEntity>? doors = null;
            foreach (var layer in _autoDoorLayers)
            {
                doors ??= ZoneDoors.DoorEntities(World, _doorScratch);
                if (!doors.TryGetValue(layer.OwnerDoorId!, out var door) || !_doorEmitters.FirstAutoStart(layer.Emitter!, door.ServerId) ||
                    ResolveRoutineEmitter(layer.Emitter!, door.ServerId) is not { } emitter) continue;
                BindAttached(emitter, new ZoneRoutineActors(door.ServerId, door.ServerId));
                // The door's intc / into, queued above, kills it or starts it again before it emits.
                emitter.Trigger(0, 0);
            }
        }

        /// <summary>
        /// Advances the actor-attached zone emitters in their entity's model space (the camera taken into it); an unbound
        /// one, or one whose entity is gone, does not emit. Bindings whose emitter has nothing more to do are dropped.
        /// </summary>
        private void UpdateAttachedEmitters(ViewportCamera camera, ZoneEnvironmentSettings environment, float frames)
        {
            if (_attachedLayers.Count == 0) return;
            float dayFraction = environment.TimeOfDayHours / 24.0f;
            Vector3 daylight = StrongestLight(environment);
            int dayOfWeek = CurrentDayOfWeek();
            int moonPhase = CurrentMoonPhaseIndex();
            foreach (var (emitter, _) in _attachedLayers)
            {
                if (!_attachedBindings.TryGetValue(emitter, out var binding) || !TryPlaceActor(binding))
                {
                    if (emitter.Particles.Count > 0) emitter.Particles.Clear();
                    continue;
                }
                if (!Matrix4x4.Invert(binding.ModelToWorld, out var worldToModel)) continue;
                var frame = new ZoneParticleFrame(Vector3.Transform(camera.Position, worldToModel), dayFraction, daylight,
                    Vector3.Normalize(Vector3.TransformNormal(camera.Forward, worldToModel)), dayOfWeek, moonPhase);
                emitter.Update(frames, frame);
            }
        }

        /// <summary>The binding's frame this frame: its door's placement, else where the entity renderer drew it, else its server place.</summary>
        private bool TryPlaceActor(AttachedBinding binding)
        {
            if (binding.DoorFrame is { } door)
            {
                binding.ModelToWorld = door;
                binding.Placed = World != null && World.TryGetByServerId(binding.ServerId, out var placed) && placed.IsSpawned;
                return binding.Placed;
            }
            if (_entityRenderer != null && _entityRenderer.ActorAnchors.TryGetValue(binding.ServerId, out var anchor))
            {
                binding.ModelToWorld = anchor.ModelToWorld;
                binding.Anchor = anchor;
                binding.Placed = true;
                return true;
            }
            binding.Anchor = null;
            if (World != null && World.TryGetByServerId(binding.ServerId, out var entity) && entity.IsSpawned)
            {
                var position = new Vector3(-entity.Position.X, -entity.Position.Y, entity.Position.Z);
                binding.ModelToWorld = EntityModelFrame * Matrix4x4.CreateRotationY(-entity.HeadingRadians - MathF.PI) * Matrix4x4.CreateTranslation(position);
                binding.Placed = true;
                return true;
            }
            binding.Placed = false;
            return false;
        }

        /// <summary>A routine started a generator with no emitter (a sound): the audio side plays it (round 4 E2).</summary>
        private void PostRoutineSound(string directory, string generator, ZoneRoutineActors actors) =>
            World?.PostZoneSound(new ZoneSoundRequest(directory, generator, actors.CasterServerId, actors.TargetServerId));

        /// <summary>A routine killed or stopped such a generator: the audio side ends its sound (#1476).</summary>
        private void PostRoutineSoundStop(string directory, string generator, ZoneRoutineActors actors) =>
            World?.PostZoneSound(new ZoneSoundRequest(directory, generator, actors.CasterServerId, actors.TargetServerId, Stop: true));

        /// <summary>Queues the live particles of the actor-attached zone emitters, each at its entity's joint reference.</summary>
        private void AddAttachedEffectDraws(ViewportCamera camera)
        {
            if (_attachedBindings.Count == 0) return;
            foreach (var effectMesh in _effectSubmeshes)
            {
                if (!effectMesh.Layer.IsActorAttached || !_emitters.TryGetValue(effectMesh.Layer, out var shared)) continue;
                AddAttachedEffectDraw(camera, effectMesh, shared);
                var own = _doorEmitters.Of(shared.Template);
                for (int i = 0; i < own.Count; i++) AddAttachedEffectDraw(camera, effectMesh, own[i]);
            }
        }

        private void AddAttachedEffectDraw(ViewportCamera camera, GpuWeatherSkySubmesh effectMesh, ZoneParticleEmitter emitter)
        {
            if (emitter.Particles.Count == 0 || !_attachedBindings.TryGetValue(emitter, out var binding) || !binding.Placed) return;
            Vector3 joint = binding.Anchor is { } posed
                ? Skeleton.ResolveJointReference(posed.Skeleton, posed.Pose.Translations, posed.Pose.Rotations, posed.Pose.Scales,
                    ActorEffectInstance.GetJointReference(emitter.Template.Definition))
                : Vector3.Zero;
            Matrix4x4 frame = DisplayFlip * Matrix4x4.CreateTranslation(joint) * binding.ModelToWorld;
            float distance = ModelEffectSortDistance(Vector3.Distance(camera.Position, binding.ModelToWorld.Translation), emitter.Template.Definition);
            _effectDrawList.Add(new EffectDraw(effectMesh, distance, emitter, frame));
        }

        private static void LogDoorEffects(int doors, int attached, ushort zoneId)
        {
            if (doors > 0 || attached > 0) GordianLog.Debug(LogCategories.Graphics, $"Zone {zoneId}: {doors} doors with effect routines, {attached} actor-attached emitters.");
        }
    }
}
