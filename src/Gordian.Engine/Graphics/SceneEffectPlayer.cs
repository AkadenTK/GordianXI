// src/Gordian.Engine/Graphics/SceneEffectPlayer.cs
using System;
using System.Collections.Generic;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Graphics;

namespace Gordian.Engine.Graphics
{
    /// <summary>
    /// Plays the effect commands of a cutscene's scene routines (<see cref="SceneRoutine"/>) on one actor: the particle
    /// generators of the scene resource DAT (an <see cref="ActorEffectSet"/> of that file, run as an
    /// <see cref="ActorEffectInstance"/>) and the routines that start and stop each other. One player serves every task of
    /// the same file on the same actor, since one task's routine kills what another's spawned (Port Jeuno event 324:
    /// <c>bl00</c> holds the black card <c>bk00</c>, <c>open</c> replaces it, <c>kill</c> removes it).
    /// <para>
    /// The command meanings were read from the retail scene DATs (2026-10-02, #192: files 51402, 51327 and 51328 of Port
    /// Jeuno event 324): op 0x02 starts a generator emitting for the command's duration (the effect routine command,
    /// <see cref="Gordian.Core.Resources.Graphics.EffectRoutineDecoder"/>); 0x1E names one generator and appears only in the
    /// <c>kill</c> routine after <c>bl00</c> started that generator, so it is read as killing it; 0x3F names two, the
    /// first always one an earlier routine left running (the black card, the open eyelid) and the second the next stage of
    /// it, so it is read as replacing the first with the second; 0x03 names another routine of the file (<c>mai2</c>
    /// runs <c>cas1</c>, <c>kie0</c> and <c>edxx</c> in order), 0x73 one the file's <c>stop</c> routine later ends with
    /// 0x5F (<c>loop</c>, <c>tama</c>), so 0x03 starts a routine, 0x73 starts one repeating and 0x5F stops one. A stopped
    /// routine starts nothing more; its particles live out their life.
    /// </para>
    /// </summary>
    public sealed class SceneEffectPlayer
    {
        private sealed class Running
        {
            public required SceneRoutine Routine;
            /// <summary>The task that started it, or -1 for a routine another routine started.</summary>
            public int TaskId;
            public bool Loop;
            public float Clock;
            public int Next;
        }

        private readonly EventSceneResource _resource;
        private readonly Dictionary<string, ZoneParticleEmitter> _byName = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<Running> _running = new();

        /// <summary>Routine nesting limit, so routines that start each other cannot grow without end.</summary>
        public const int MaxRunning = 64;

        public SceneEffectPlayer(EventSceneResource resource, ActorEffectSet effects, int seed = 0)
        {
            _resource = resource ?? throw new ArgumentNullException(nameof(resource));
            Instance = new ActorEffectInstance(effects ?? throw new ArgumentNullException(nameof(effects)), seed);
            foreach (var (layer, emitter) in Instance.Emitters)
            {
                // Nothing in a scene file runs by itself: an auto-running generator emits from its spawn until it is killed.
                emitter.StartsOnTrigger = true;
                if (!emitter.Template.ChildOnly) _byName.TryAdd(layer.Name, emitter);
            }
        }

        public ActorEffectInstance Instance { get; }

        /// <summary>
        /// How many frames the actor's own routine of a name runs, for a link that waits on it (op 0x3C,
        /// <see cref="SceneCommand.Waits"/>): the routine that links it starts nothing more until then. A spell's <c>main</c>
        /// waits on the caster's release (Hume male's <c>shwh</c>: 61 frames) before its target stages (#772). Null, or 0 for
        /// a routine the actor lacks, waits for nothing.
        /// </summary>
        public Func<string, int>? ActorRoutineFrames { get; set; }

        /// <summary>Routines still running (looping ones until they are stopped).</summary>
        public int RunningCount => _running.Count;

        /// <summary>Whether nothing runs and no particle is alive: the player can be dropped.</summary>
        public bool IsIdle
        {
            get
            {
                if (_running.Count > 0) return false;
                foreach (var (_, emitter) in Instance.Emitters)
                {
                    if (emitter.Particles.Count > 0) return false;
                }
                return true;
            }
        }

        /// <summary>Whether the generator draws in front of the camera (setup flag 0x04: the blink's black cards and masks).</summary>
        public static bool IsCameraSpace(ZoneEmitterTemplate template) => IsCameraSpace(template.Definition);

        /// <summary>As <see cref="IsCameraSpace(ZoneEmitterTemplate)"/>, for the generator that places a template (<see cref="ActorEffectInstance.PlacementOf"/>).</summary>
        public static bool IsCameraSpace(ParticleGeneratorDefinition placement) => placement.Setup?.FollowCamera == true;

        /// <summary>
        /// Whether a scene generator follows the camera across the ground in the scene's own orientation, rather than
        /// drawing in the camera's space (#459 round 4): it follows the camera (setup flag 0x04) without its position being
        /// in camera space (0x0C). Lower Delkfutt's Tower's event 37 draws its sea that way (51252 <c>sea1</c>-<c>sea3</c>
        /// on <c>1sea</c>, a disc whose rim rises to the horizon, scaled 50; <c>fgd1</c> / <c>fgd2</c>, <c>cor1</c>,
        /// <c>kira</c>): anchored at the stage's origin, its rim crossed the middle of the shot as a line between two
        /// colours, where retail's sea is one surface. The screen overlays set both bits (324's blink cards, 51252's
        /// <c>fls?</c> / <c>zero</c> flashes). The height is not followed: the sea stays at its level, as the camera climbs
        /// to Bahamut (*inferred*: followed, the camera would sit in the sea plane).
        /// </summary>
        public static bool FollowsCameraPosition(ZoneEmitterTemplate template) => FollowsCameraPosition(template.Definition);

        /// <summary>As <see cref="FollowsCameraPosition(ZoneEmitterTemplate)"/>, for the generator that places a template (<see cref="ActorEffectInstance.PlacementOf"/>).</summary>
        public static bool FollowsCameraPosition(ParticleGeneratorDefinition placement) =>
            placement.Setup is { FollowCamera: true, LocalPositionInCameraSpace: false };

        /// <summary>Starts a routine of the file as task <paramref name="taskId"/>; false when the file has no such routine.</summary>
        public bool Start(int taskId, string routine)
        {
            if (!_resource.TryGetRoutine(routine, out var scene)) return false;
            Add(taskId, scene, loop: false);
            return true;
        }

        /// <summary>
        /// Stops the routine task <paramref name="taskId"/> runs (0x52 / 0xA3). Routines it started go on: the scene files
        /// stop those by name (51327's <c>stop</c> ends <c>loop</c> and <c>tama</c>).
        /// </summary>
        public void Stop(int taskId)
        {
            foreach (var run in _running)
            {
                if (run.TaskId == taskId) End(run);
            }
            _running.RemoveAll(r => r.Next >= r.Routine.Commands.Count && !r.Loop);
        }

        /// <summary>
        /// Stops routine <paramref name="routine"/> and every generator it (or a routine it starts) spawns from emitting,
        /// whether it still runs or already ran all its commands (a chant circle's routine spawns its generators for 1800
        /// frames in its first ticks and is done). Live particles finish their lives.
        /// </summary>
        public void StopRoutineAndGenerators(string routine)
        {
            StopRoutine(routine);
            StopGenerators(routine, 0);

            void StopGenerators(string name, int depth)
            {
                if (depth > 4 || !_resource.TryGetRoutine(name, out var found)) return;
                foreach (var command in found.Commands)
                {
                    if (command.Kind == SceneCommandKind.SpawnGenerator && _byName.TryGetValue(command.Reference, out var emitter)) emitter.StopEmitting();
                    else if (command.Kind is SceneCommandKind.StartRoutine or SceneCommandKind.LoopRoutine && command.Reference != name)
                    {
                        StopRoutine(command.Reference);
                        StopGenerators(command.Reference, depth + 1);
                    }
                }
            }
        }

        /// <summary>Stops the running routine <paramref name="routine"/> by name, as op 0x5F does (its particles live out their life).</summary>
        public void StopRoutine(string routine)
        {
            foreach (var run in _running)
            {
                if (string.Equals(run.Routine.Name, routine, StringComparison.Ordinal)) End(run);
            }
            _running.RemoveAll(r => r.Next >= r.Routine.Commands.Count && !r.Loop);
        }

        /// <summary>Stops every routine and removes every particle.</summary>
        public void Kill()
        {
            _running.Clear();
            foreach (var (_, emitter) in Instance.Emitters) emitter.Kill();
        }

        /// <summary>
        /// Runs the commands due in the next <paramref name="frames"/> 60 Hz frames, then advances the generators:
        /// <paramref name="actorFrame"/> carries the camera in the actor's model space, <paramref name="cameraFrame"/> in
        /// the camera's own space (for <see cref="IsCameraSpace"/> generators), <paramref name="followFrame"/> in the frame
        /// that follows the camera across the ground (for <see cref="FollowsCameraPosition"/> ones).
        /// </summary>
        public void Update(float frames, in ZoneParticleFrame actorFrame, in ZoneParticleFrame cameraFrame, in ZoneParticleFrame followFrame)
        {
            Advance(frames);
            foreach (var (_, emitter) in Instance.Emitters)
            {
                // A child generator runs in its parent's space (#593), as it is drawn.
                var placement = Instance.PlacementOf(emitter.Template);
                emitter.Update(frames, FollowsCameraPosition(placement) ? followFrame : IsCameraSpace(placement) ? cameraFrame : actorFrame);
            }
        }

        /// <summary>As <see cref="Update(float, in ZoneParticleFrame, in ZoneParticleFrame, in ZoneParticleFrame)"/>, following generators in the camera's space.</summary>
        public void Update(float frames, in ZoneParticleFrame actorFrame, in ZoneParticleFrame cameraFrame) =>
            Update(frames, actorFrame, cameraFrame, cameraFrame);

        /// <summary>Runs the commands due in the next <paramref name="frames"/> frames (without moving particles).</summary>
        public void Advance(float frames)
        {
            // Routines a command starts run from this frame on, in the same pass.
            for (int i = 0; i < _running.Count; i++)
            {
                var run = _running[i];
                run.Clock += frames;
                var commands = run.Routine.Commands;
                while (true)
                {
                    while (run.Next < commands.Count && commands[run.Next].StartFrame <= run.Clock)
                    {
                        Execute(run, commands[run.Next++]);
                    }
                    if (run.Next < commands.Count || !run.Loop) break;
                    float length = Math.Max(1, run.Routine.TotalFrames);
                    if (run.Clock < length) break;
                    run.Clock -= length;
                    run.Next = 0;
                }
            }
            _running.RemoveAll(r => !r.Loop && r.Next >= r.Routine.Commands.Count);
        }

        private void Execute(Running run, SceneCommand command)
        {
            switch (command.Kind)
            {
                case SceneCommandKind.SpawnGenerator:
                    if (_byName.TryGetValue(command.Reference, out var spawned)) spawned.Trigger(0, command.Duration);
                    break;
                case SceneCommandKind.KillGenerator:
                    if (_byName.TryGetValue(command.Reference, out var killed)) killed.Kill();
                    break;
                case SceneCommandKind.StopGenerator:
                    if (_byName.TryGetValue(command.Reference, out var stopped)) stopped.StopEmitting();
                    break;
                case SceneCommandKind.ReplaceGenerator:
                    if (_byName.TryGetValue(command.Reference, out var replaced)) replaced.Kill();
                    if (_byName.TryGetValue(command.Reference2, out var next)) next.Trigger(0, command.Duration);
                    break;
                case SceneCommandKind.StartRoutine:
                case SceneCommandKind.LoopRoutine:
                    if (_running.Count < MaxRunning && _resource.TryGetRoutine(command.Reference, out var routine))
                    {
                        Add(-1, routine, command.Kind == SceneCommandKind.LoopRoutine);
                    }
                    break;
                case SceneCommandKind.LinkActorRoutine when command.Waits && ActorRoutineFrames != null:
                    // The routine's clock holds while the actor's routine runs: its later commands come that much later.
                    run.Clock -= Math.Max(0, ActorRoutineFrames(command.Reference));
                    break;
                case SceneCommandKind.StopRoutine:
                    foreach (var other in _running)
                    {
                        // A stopped routine ends with this pass: nothing more of it runs.
                        if (string.Equals(other.Routine.Name, command.Reference, StringComparison.Ordinal)) End(other);
                    }
                    break;
            }
        }

        private void Add(int taskId, SceneRoutine routine, bool loop)
        {
            // The same routine started again on this actor starts over (the old run is dropped after this pass).
            foreach (var run in _running)
            {
                if (ReferenceEquals(run.Routine, routine)) End(run);
            }
            _running.Add(new Running { Routine = routine, TaskId = taskId, Loop = loop });
        }

        private static void End(Running run)
        {
            run.Loop = false;
            run.Next = run.Routine.Commands.Count;
        }
    }
}
