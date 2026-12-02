// src/Gordian.Engine/Graphics/ActorEffects.cs
using System;
using System.Collections.Generic;
using System.Numerics;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Containers;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;

namespace Gordian.Engine.Graphics
{
    /// <summary>
    /// One actor's running copy of its model's effects: an emitter per layer, the auto-running (idle) generators emitting
    /// from spawn, the rest waiting for <see cref="Play"/>. Particles are simulated in the actor's model space (raw DAT
    /// axes, Y down, around the actor's feet); the renderer places them with the actor's transform, offset to the joint
    /// reference each generator attaches to (<see cref="GetJointReference"/>).
    /// Attachment semantics referenced from xi-model-viewer (https://github.com/vekien/xi-model-viewer,
    /// ui/js/particle/runtime.js attachment source and ui/js/renderer.js getActorAttachPosition).
    /// </summary>
    public sealed class ActorEffectInstance
    {
        private readonly Dictionary<ZoneEmitterTemplate, ZoneParticleEmitter> _byTemplate = new(ReferenceEqualityComparer.Instance);
        private readonly List<(WeatherSkyLayer Layer, ZoneParticleEmitter Emitter)> _emitters = new();
        private readonly Dictionary<ZoneEmitterTemplate, ZoneEmitterTemplate> _parentOf = new(ReferenceEqualityComparer.Instance);

        public ActorEffectInstance(ActorEffectSet effects, int seed = 0)
        {
            Effects = effects ?? throw new ArgumentNullException(nameof(effects));
            for (int i = 0; i < effects.Layers.Count; i++)
            {
                var layer = effects.Layers[i];
                var emitter = new ZoneParticleEmitter(layer.Emitter!, seed + i);
                // A state-driven model's state effects wait for their routine (#257).
                if (effects.StateTriggered.Contains(emitter.Template)) emitter.StartsOnTrigger = true;
                _emitters.Add((layer, emitter));
                _byTemplate[emitter.Template] = emitter;
            }
            foreach (var (_, emitter) in _emitters)
            {
                emitter.ChildResolver = template => _byTemplate.TryGetValue(template, out var child) ? child : null;
                foreach (var child in emitter.Template.Children.Values)
                {
                    if (!ReferenceEquals(child, emitter.Template)) _parentOf.TryAdd(child, emitter.Template);
                }
            }
            // A state-driven model appears in its idle state: the routines its ids0 links (the campfire's flames, #425).
            foreach (string link in effects.IdleStateLinks) Play(link);
            // A worn weapon's equip routines (the Afterglow, #8): the repeating ones replay at their own length.
            foreach (var start in effects.EquippedRoutines)
            {
                if (!Effects.Routines.TryGetValue(start.RoutineId, out var routine)) continue;
                PlayAt(routine, start.StartFrame);
                if (start.Repeats && routine.TotalFrames > 0) _loops.Add(new RoutineLoop(routine, start.StartFrame));
            }
        }

        private sealed class RoutineLoop(WeatherRoutineVariant routine, float firstStart)
        {
            public WeatherRoutineVariant Routine { get; } = routine;

            /// <summary>Frames until the routine starts over.</summary>
            public float UntilNext { get; set; } = firstStart + routine.TotalFrames;
        }

        private readonly List<RoutineLoop> _loops = new();

        /// <summary>Whether <see cref="Stop"/> has ended the instance's emission; it is dropped once its particles are gone.</summary>
        public bool IsStopping { get; private set; }

        /// <summary>Whether any emitter still has live particles.</summary>
        public bool HasParticles
        {
            get
            {
                foreach (var (_, emitter) in _emitters)
                {
                    if (emitter.Particles.Count > 0) return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Ends every loop and every emitter's emission; live particles finish their lives. A weapon taken off plays its
        /// <c>!kl?</c>, which stops its generators with op 0x2D the same way.
        /// </summary>
        public void Stop()
        {
            IsStopping = true;
            _loops.Clear();
            foreach (var (_, emitter) in _emitters) emitter.StopEmitting();
        }

        public ActorEffectSet Effects { get; }

        public IReadOnlyList<(WeatherSkyLayer Layer, ZoneParticleEmitter Emitter)> Emitters => _emitters;

        /// <summary>
        /// The generator whose attachment places <paramref name="template"/>'s particles: its own for a generator a routine
        /// spawns, its parent's (up the chain) for a child-only one. A child particle is born at its parent particle's
        /// position (0x45) or its own base, in the space of the generator that emitted the parent, whatever attach its own
        /// header names. Retail level up (<c>ROM/13/35</c>): the text <c>g000</c> rides joint reference 1 and its trail
        /// child <c>g004</c> names no attach, so placing the child by its own (the model origin) drew a second "Level Up !!"
        /// at the feet (#581 round 2). Child placement referenced from xi-model-viewer
        /// (https://github.com/vekien/xi-model-viewer, ui/js/particle/runtime.js: a child takes its creator's associated
        /// position, <c>useParentAssociatedPositionOnly</c>).
        /// </summary>
        public ParticleGeneratorDefinition PlacementOf(ZoneEmitterTemplate template)
        {
            ArgumentNullException.ThrowIfNull(template);
            var current = template;
            for (int depth = 0; depth < 8 && current.ChildOnly && _parentOf.TryGetValue(current, out var parent); depth++) current = parent;
            return current.Definition;
        }

        /// <summary>
        /// The actor the last routine played toward (server id; 0 = none): the target-side generators ride it
        /// (<see cref="RidesTarget"/>). The Home Point's <c>bind</c>, played toward the player who sets it (#750), starts
        /// <c>pou1</c> on the crystal and, 24 frames on, <c>tub0</c> / <c>pou0</c> / <c>sil2</c> (<c>TargetActor</c>) on
        /// the player. A later routine toward another actor takes the live target-side particles with it.
        /// </summary>
        public uint TargetId { get; private set; }

        /// <summary>
        /// Whether <paramref name="template"/>'s particles ride <see cref="TargetId"/> rather than the actor: a target-side
        /// generator (<see cref="ActionEffectPlayer.IsTargetSide"/>, by its placement, <see cref="PlacementOf"/>) while a
        /// routine has a target. Without one they ride the actor.
        /// </summary>
        public bool RidesTarget(ZoneEmitterTemplate template) => TargetId != 0 && ActionEffectPlayer.IsTargetSide(PlacementOf(template));

        /// <summary>
        /// Plays one of the model's routines on the actor toward <paramref name="targetId"/> (starts its generators at their
        /// routine times; 0 = no target). Returns false when the model has no routine of that name.
        /// </summary>
        public bool Play(string routineId, uint targetId = 0)
        {
            if (string.IsNullOrEmpty(routineId) || !Effects.Routines.TryGetValue(routineId, out var routine)) return false;
            TargetId = targetId;
            PlayAt(routine, 0);
            return true;
        }

        /// <summary>
        /// Plays one of the model's routines that a motion routine reaches (<c>ActionEffectTracker</c>: the casket's opening
        /// glow <c>ef00</c>, #710 round 5), starting only the generators that end by themselves. A state-driven model's state
        /// generators (<see cref="ZoneParticleEmitter.StartsOnTrigger"/>) emit until a routine kills them, and a generator
        /// whose particles never expire keeps each start's particles; the routines that kill or stop them (ops 0x1E / 0x2D:
        /// model 1796's <c>rkil</c> after <c>sp00</c> starts <c>rlop</c>, Synthesis Focuser II's <c>bsof</c> after
        /// <c>sp01</c> starts <c>bson</c>, model 1056's <c>pstp</c> after <c>ini1</c> starts <c>pstr</c>) start nothing and
        /// are not played on actors, so those generators are left out. <paramref name="targetId"/> as for <see cref="Play"/>.
        /// Returns false when the model has no routine of that name.
        /// </summary>
        public bool PlayEnding(string routineId, uint targetId = 0)
        {
            if (string.IsNullOrEmpty(routineId) || !Effects.Routines.TryGetValue(routineId, out var routine)) return false;
            TargetId = targetId;
            PlayAt(routine, 0, endingOnly: true);
            return true;
        }

        private void PlayAt(WeatherRoutineVariant routine, int delayFrames, bool endingOnly = false)
        {
            foreach (var spawn in routine.Spawns)
            {
                if (!_byTemplate.TryGetValue(spawn.Template, out var emitter)) continue;
                if (endingOnly && (emitter.StartsOnTrigger || emitter.LivesForever)) continue;
                emitter.Trigger(delayFrames + spawn.StartFrame, spawn.Duration);
            }
        }

        /// <summary>
        /// Advances every emitter by <paramref name="frames"/> 60 Hz effect frames. <paramref name="frame"/> carries the
        /// camera in the actor's model space.
        /// </summary>
        public void Update(float frames, in ZoneParticleFrame frame) => Update(frames, frame, frame);

        /// <summary>
        /// As <see cref="Update(float, in ZoneParticleFrame)"/>, with the generators that ride the target
        /// (<see cref="RidesTarget"/>) advanced in its model space (<paramref name="targetFrame"/>).
        /// </summary>
        public void Update(float frames, in ZoneParticleFrame frame, in ZoneParticleFrame targetFrame)
        {
            foreach (var loop in _loops)
            {
                loop.UntilNext -= frames;
                while (loop.UntilNext <= 0f)
                {
                    // Started where it fell in this step, so the cycle keeps its length.
                    PlayAt(loop.Routine, Math.Max(0, (int)MathF.Round(loop.UntilNext + frames)));
                    loop.UntilNext += loop.Routine.TotalFrames;
                }
            }
            foreach (var (_, emitter) in _emitters) emitter.Update(frames, RidesTarget(emitter.Template) ? targetFrame : frame);
        }

        /// <summary>
        /// The skeleton joint reference a generator attaches to: the source reference (attach bits 4-9) for source-side
        /// attach types, the target reference (bits 10-15) for target-side ones, on the actor they ride
        /// (<see cref="RidesTarget"/>). A target-side generator whose target reference is 0 takes its source reference:
        /// the Home Point's <c>pou0</c> (<c>TargetActor</c>, bits 4-9 = 21, bits 10-15 = 0) glows at the player's chest
        /// (reference 21, <see cref="Skeleton.CentreReferenceIndex"/>) in the retail client on LandSandBoat
        /// (Southern San d'Oria, Galka, 2026-12-02, #750), not at the feet. PROVISIONAL: that generator is the only one
        /// checked. Of the target-side generators, 580 of 17,630 in the presentation files 2800-5199 (<c>cri1</c>,
        /// <c>pik4</c>-<c>pik8</c>, <c>kir1</c> at 21) and 76 of 957 in models 1-3000 set only bits 4-9; none in
        /// <c>ROM/0/0</c>, whose hit sparks (#699) name the target's reference 49 in bits 10-15. <b>Beyond xi-model-viewer.</b>
        /// </summary>
        public static int GetJointReference(ParticleGeneratorDefinition generator) => generator.AttachType switch
        {
            ParticleAttachType.TargetActor or ParticleAttachType.TargetActorSourceFacing or ParticleAttachType.TargetToSourceBasis
                => generator.AttachedJoint1 != 0 ? generator.AttachedJoint1 : generator.AttachedJoint0,
            _ => generator.AttachedJoint0
        };
    }
}
