// src/Gordian.App/Audio/ActionSoundTracker.cs
using System;
using System.Collections.Generic;
using System.Numerics;
using Gordian.Core.Animation;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Core.World;
using Gordian.Engine.Graphics;

namespace Gordian.App.Audio
{
    /// <summary>
    /// A combat or action sound to play: which sound, where. <paramref name="HeldBy"/>: the actor whose action holds it, so
    /// it stops when that action ends (#804: a chant's sound). <paramref name="Stop"/>: no sound, but the end of
    /// <paramref name="HeldBy"/>'s action, whose held sounds stop.
    /// </summary>
    public readonly record struct ActionSoundEvent(int SoundId, Vector3 Position, uint HeldBy = 0, bool Stop = false);

    /// <summary>What <see cref="ActionSoundTracker"/> needs of an actor each frame.</summary>
    /// <param name="Id">Server id.</param>
    /// <param name="Position">Position (internal space).</param>
    /// <param name="Model">The model its animation last used, or null.</param>
    /// <param name="Routine">The name of the action routine playing, or null.</param>
    /// <param name="ActionSerial">Changes with every routine start (<see cref="EntityAnimationState.ActionSerial"/>).</param>
    /// <param name="ActionTicks">Routine ticks since the start.</param>
    /// <param name="ReactionSerial">Changes with every hit reaction (<see cref="EntityAnimationState.ReactionSerial"/>).</param>
    /// <param name="LastReaction">The last hit reaction.</param>
    /// <param name="IsDead">Whether the actor is dead (its death motion plays).</param>
    /// <param name="IsAttackRound">Whether the playing action is a melee attack (a swing or counter, S2C 0x028 basic attack).</param>
    /// <param name="OffHand">Whether the playing action is an off-hand attack (the result's <c>sub_kind</c> 1).</param>
    /// <param name="Cues">
    /// The sounds of a playing action presentation (#132: a weapon skill's <c>main</c>, through its DAT's routines and the
    /// actor's), played instead of <paramref name="Routine"/>'s; null otherwise.
    /// </param>
    /// <param name="Effects">
    /// The effects the playing routine or presentation starts (<see cref="ActionEffectTracker.CuesOf"/>), whose shared
    /// <c>ROM/0/0</c> routines carry the chant and release sounds (#804); null for none.
    /// </param>
    public readonly record struct ActorSoundState(uint Id, Vector3 Position, EntityModel? Model, string? Routine, int ActionSerial,
        float ActionTicks, int ReactionSerial, HitReaction LastReaction, bool IsDead, bool IsAttackRound = false, bool OffHand = false,
        IReadOnlyList<RoutineSoundCue>? Cues = null, IReadOnlyList<RoutineEffectCue>? Effects = null);

    /// <summary>
    /// Combat and action sounds (#41): plays the sounds an actor's motion routines carry, on the routine clock, so they
    /// follow the motions the action playback (Phase 5D.1) starts from S2C 0x028: the swing's whoosh and the weapon's
    /// draw / sheathe, the attack cry (<c>atk0</c>), a hit's sounds (the target's <c>damg</c>, which runs the attacker's
    /// <c>chit</c>: its weapon's or its own hit sound), guard / parry / block, and the death cry of <c>dead</c>. Which
    /// routine holds which sound is documented on <see cref="Gordian.Core.Resources.Graphics.RoutineSoundCollector"/>.
    /// The shared <c>ROM/0/0</c> routines an action links play their sounds with it (#804, <see cref="SharedRoutineSounds"/>):
    /// a chant's circle (white magic <c>ner2</c>: 5032) and a release's flash (<c>eis4</c>: 5017). A chant's sound is
    /// held: it stops when the chant's action ends (the release starts, or the chant is interrupted or replaced), as the
    /// release's stop routine kills it in retail (<c>stwh</c>: op 0x1E on <c>gn2s</c>).
    /// </summary>
    /// <remarks>
    /// Retail runs <c>atk0</c> for every melee attack: it links the cry <c>vatk</c> and picks the swing with op 0x24, which
    /// GordianXI's playback does instead (it plays the swing routine directly), so the tracker adds <c>atk0</c>'s sounds when
    /// a melee swing starts; before that no attack cry was ever heard (in-game round 1, Pinetorum Mandragora).
    /// With dual wield an off-hand swing or hit uses the sub weapon's routines (<see cref="EntityModel.GetRoutineSounds"/>).
    /// Provisional: a random choice (op 0x3D / 0x3E) is uniform, silent members included (a Mandragora's <c>vatk</c>: four
    /// cries, three silent, 57 %, close to the 60-70 % of rounds heard in retail); every sound plays at its actor; the
    /// reaction's routines play from their start when the reaction is applied, with the hand of the attacker's current swing.
    /// The shared hit routines' sounds come from <see cref="SharedHitRoutines"/> (#328), a presentation's from its own DAT
    /// (<see cref="ActorSoundState.Cues"/>), the shared routines an action links from <see cref="SharedRoutineSounds"/> (#804).
    /// </remarks>
    public sealed class ActionSoundTracker
    {
        /// <summary>
        /// Actors further than this from the listener are not tracked: retail combat sounds fade with distance and are
        /// silent by about 25-30 yalms (the maintainer's retail check, 2026-10-07; 30 chosen).
        /// </summary>
        public const float HearingRange = 30f;

        /// <summary>The routine retail runs for each melee attack (its sounds: the attack cry).</summary>
        public const string AttackRoundRoutine = "atk0";

        private readonly Dictionary<uint, Tracked> _actors = new();
        private readonly HashSet<uint> _seen = new();
        private readonly Func<int, int> _random;
        private readonly Func<EntityModel, string, bool, IReadOnlyList<RoutineSoundCue>> _sounds;
        private readonly Func<HitReaction, IReadOnlyList<int>>? _sharedHitSounds;
        private readonly Func<string, IReadOnlyList<RoutineSoundCue>>? _sharedSounds;
        private readonly Func<double> _clock;
        private readonly HashSet<uint> _holding = new();
        private readonly Dictionary<uint, Tail> _tails = new();
        private readonly List<Detached> _detached = new();

        /// <summary>An effect's sounds playing on an actor apart from its body's routine (#581), on wall time.</summary>
        private sealed class Detached
        {
            public required uint ActorId { get; init; }
            public required IReadOnlyList<RoutineSoundCue> Cues { get; init; }
            public required double Start { get; init; }
            public float Ticks { get; set; } = -1f;
        }

        /// <summary>
        /// A presentation whose body motion ended before its routine (#328): Cure's <c>main</c> runs 304 ticks on Hume male (#772), the body
        /// only 121, and the late sounds still play, on wall time from the last routine tick seen.
        /// </summary>
        private sealed class Tail
        {
            public required IReadOnlyList<RoutineSoundCue> Cues { get; init; }
            public int Serial { get; set; }
            public float Ticks { get; set; }
            public double Seconds { get; set; }
        }

        /// <param name="random">Picks an index below its argument (a random choice); <see cref="Random.Shared"/> by default.</param>
        /// <param name="sounds">A model's sounds for a routine and hand; <see cref="EntityModel.GetRoutineSounds"/> by default.</param>
        /// <param name="sharedHitSounds">
        /// The sounds the shared <c>ROM/0/0</c> hit routines play for a melee or ranged hit (#328, <see cref="SharedHitRoutines.HitSounds"/>:
        /// additional effect, critical hit, spikes), or null for none.
        /// </param>
        /// <param name="clock">Wall time in seconds; the <see cref="System.Diagnostics.Stopwatch"/> by default.</param>
        /// <param name="sharedSounds">
        /// A shared <c>ROM/0/0</c> routine's sounds by name (#804, <see cref="SharedRoutineSounds.Of"/>), or null for none.
        /// </param>
        public ActionSoundTracker(Func<int, int>? random = null, Func<EntityModel, string, bool, IReadOnlyList<RoutineSoundCue>>? sounds = null,
            Func<HitReaction, IReadOnlyList<int>>? sharedHitSounds = null, Func<double>? clock = null,
            Func<string, IReadOnlyList<RoutineSoundCue>>? sharedSounds = null)
        {
            _clock = clock ?? (() => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency);
            _random = random ?? Random.Shared.Next;
            _sounds = sounds ?? ((model, name, offHand) => model.GetRoutineSounds(name, offHand));
            _sharedHitSounds = sharedHitSounds;
            _sharedSounds = sharedSounds;
        }

        /// <summary>
        /// Snapshot of a world entity. Only a routine of the actor's own model counts: an event gesture from a motion
        /// bank is not one, and the model's routine of the same name would be the wrong sounds.
        /// </summary>
        public static ActorSoundState Snapshot(WorldEntity entity)
        {
            EntityAnimationState a = entity.Animation;
            MotionRoutine? active = a.ActiveRoutine;
            string? routine = active is not null && a.Model is { } model && model.MotionRoutines.TryGetValue(active.Name, out var own)
                && ReferenceEquals(own, active) ? active.Name : null;
            ActionRequest? request = a.ActiveRequest;
            // A presentation's main (#132) is not the model's: its sounds come through the presentation's own routines.
            IReadOnlyList<RoutineSoundCue>? cues = null;
            if (routine == null && active is not null && a.Model is { } actorModel && request?.Asset is { Motion: { } bank } asset
                && ReferenceEquals(bank.BuildOnModel(actorModel, ActionAsset.MainRoutine, request.HasSeveralTargets), active))
            {
                // Its sound commands and its audio generators (#328: most spells and job abilities sound through these).
                cues = asset.GetSoundsOnModel(actorModel, request.HasSeveralTargets);
            }
            bool attack = cues == null && request is { Motion: ActionMotion.Swing or ActionMotion.Counter };
            IReadOnlyList<RoutineEffectCue>? effects = (routine != null || cues != null) && active is not null && a.Model is { } effectModel
                ? ActionEffectTracker.CuesOf(effectModel, active, request) : null;
            return new ActorSoundState(entity.ServerId, entity.Position, a.Model, routine, a.ActionSerial, a.ActionTicks,
                a.ReactionSerial, a.LastReaction, a.Current == AnimationCategory.Death, attack, attack && a.IsOffHandAttack, cues, effects);
        }

        /// <summary>
        /// Snapshot of the mount <paramref name="entity"/> rides, as an actor of its own (<see cref="MountModels.ActorKey"/>):
        /// the routine its mount plays, when it is one of the mount model's own (#437: the chocobo's dig <c>chor</c> plays
        /// <c>ROM/169/11</c>'s sound pointer <c>8077</c>, op 0x0A, at ticks 64, 78, 102 and 110). Null for a player not riding.
        /// </summary>
        public static ActorSoundState? SnapshotMount(WorldEntity entity)
        {
            if (!entity.Mount.IsMounted) return null;
            EntityAnimationState a = entity.MountAnimation;
            MotionRoutine? active = a.ActiveRoutine;
            string? routine = active is not null && a.Model is { } model && model.MotionRoutines.TryGetValue(active.Name, out var own)
                && ReferenceEquals(own, active) ? active.Name : null;
            return new ActorSoundState(MountModels.ActorKey(entity.ServerId), entity.Position, a.Model, routine, a.ActionSerial, a.ActionTicks,
                0, default, false);
        }

        /// <summary>Checks every drawn actor near the listener and adds the sounds due this frame.</summary>
        public void Update(IEnumerable<WorldEntity> entities, Vector3 listener, Func<uint, ActorSoundState?> lookup, List<ActionSoundEvent> into)
        {
            _seen.Clear();
            foreach (WorldEntity entity in entities)
            {
                if (entity.IsDrawn && Vector3.DistanceSquared(entity.Position, listener) <= HearingRange * HearingRange)
                {
                    Step(Snapshot(entity), lookup, into);
                    if (SnapshotMount(entity) is { } mount) Step(mount, lookup, into);
                }
            }

            Forget(into);
            PlayDetached(lookup, into);
        }

        /// <summary>
        /// Plays <paramref name="cues"/> on an actor from <paramref name="startSeconds"/> on wall time (the routine clock, 60
        /// ticks a second), apart from its body: the level up and level down effects (#581), which play beside whatever
        /// the body is doing. Each sound plays where the actor is when it falls due; an actor no longer known drops them.
        /// </summary>
        public void StartDetached(uint actorId, IReadOnlyList<RoutineSoundCue> cues, double startSeconds)
        {
            ArgumentNullException.ThrowIfNull(cues);
            if (cues.Count > 0)
            {
                _detached.Add(new Detached { ActorId = actorId, Cues = cues, Start = startSeconds });
            }
        }

        /// <summary>Adds the detached sounds due by now (<see cref="Update"/> calls it; tests drive it directly).</summary>
        public void PlayDetached(Func<uint, ActorSoundState?> lookup, List<ActionSoundEvent> into)
        {
            if (_detached.Count == 0)
            {
                return;
            }

            double now = _clock();
            for (int i = _detached.Count - 1; i >= 0; i--)
            {
                Detached running = _detached[i];
                float ticks = (float)((now - running.Start) * EntityAnimationState.RoutineTicksPerSecond);
                if (lookup(running.ActorId) is not { } actor)
                {
                    _detached.RemoveAt(i);
                    continue;
                }

                Play(running.Cues, running.Ticks, ticks, actor, into);
                running.Ticks = ticks;
                if (ticks >= running.Cues[^1].Tick)
                {
                    _detached.RemoveAt(i);
                }
            }
        }

        /// <summary>Advances one actor (tests drive this directly); call <see cref="Forget"/> after a frame's steps.</summary>
        public void Step(ActorSoundState actor, Func<uint, ActorSoundState?> lookup, List<ActionSoundEvent> into)
        {
            _seen.Add(actor.Id);
            if (!_actors.TryGetValue(actor.Id, out Tracked last))
            {
                // First seen: nothing replays from before it came into range.
                _actors[actor.Id] = new Tracked(actor.ActionSerial, actor.ActionTicks, actor.ReactionSerial, actor.IsDead, null);
                return;
            }

            EntityModel? model = actor.Model;
            double now = _clock();
            bool started = actor.ActionSerial != last.ActionSerial;
            bool playing = actor.Cues != null || actor.Routine is { Length: > 0 };
            if ((started || !playing) && _holding.Remove(actor.Id))
            {
                // The action that held a sound (a chant's) is over: the release started, or it was interrupted or replaced.
                into.Add(new ActionSoundEvent(0, actor.Position, actor.Id, Stop: true));
            }

            // The action's sounds with its shared routines' (#804), worked out once when it starts.
            IReadOnlyList<RoutineSoundCue>? sounds = !playing ? null : !started && last.Sounds is { } known ? known : ActionSounds(actor);
            if (actor.Cues is null && _tails.TryGetValue(actor.Id, out Tail? tail))
            {
                float ticks = tail.Ticks + (float)((now - tail.Seconds) * EntityAnimationState.RoutineTicksPerSecond);
                Play(tail.Cues, tail.Ticks, ticks, actor, into);
                tail.Ticks = ticks;
                tail.Seconds = now;
                if (tail.Cues.Count == 0 || ticks >= tail.Cues[^1].Tick)
                {
                    _tails.Remove(actor.Id);
                }
            }

            if (actor.Cues != null && sounds is { } presentation)
            {
                Play(presentation, started ? -1f : last.ActionTicks, actor.ActionTicks, actor, into);
                if (presentation.Count > 0 && actor.ActionTicks < presentation[^1].Tick)
                {
                    if (!_tails.TryGetValue(actor.Id, out Tail? running) || running.Serial != actor.ActionSerial || !ReferenceEquals(running.Cues, presentation))
                    {
                        _tails[actor.Id] = running = new Tail { Cues = presentation };
                    }
                    running.Serial = actor.ActionSerial;
                    running.Ticks = actor.ActionTicks;
                    running.Seconds = now;
                }
                else
                {
                    _tails.Remove(actor.Id);
                }
            }
            else if (model is not null && sounds is { } routineSounds)
            {
                float from = started ? -1f : last.ActionTicks;
                Play(routineSounds, from, actor.ActionTicks, actor, into);
                if (started && actor.IsAttackRound)
                {
                    Play(_sounds(model, AttackRoundRoutine, actor.OffHand), float.NegativeInfinity, float.PositiveInfinity, actor, into);
                }
            }

            if (model is not null && actor.ReactionSerial != last.ReactionSerial
                && SharedHitRoutines.ReactionRoutine(actor.LastReaction.Category, actor.LastReaction.Resolution) is { } reaction)
            {
                foreach (RoutineSoundCue cue in _sounds(model, reaction, false))
                {
                    if (!cue.IsTargetLink)
                    {
                        Emit(cue, actor, into);
                    }
                    else if (lookup(actor.LastReaction.AttackerId) is { Model: { } attackerModel } attacker)
                    {
                        // damg runs chit on the attacker (ldam lhit, #699): the hand's weapon (or its own) hit sound, heard
                        // where the hit lands.
                        foreach (RoutineSoundCue hit in _sounds(attackerModel, cue.TargetRoutine, attacker.OffHand))
                        {
                            if (!hit.IsTargetLink)
                            {
                                Emit(hit, actor, into);
                            }
                        }
                    }
                }
            }

            if (actor.ReactionSerial != last.ReactionSerial && SharedHitRoutines.HitRoutine(actor.LastReaction.Category) != null
                && _sharedHitSounds?.Invoke(actor.LastReaction) is { Count: > 0 } shared)
            {
                // A melee swing's dada or a ranged attack's ldad (#699): the shared routines' additional effect, critical and
                // spike sounds, at the target.
                foreach (int id in shared) into.Add(new ActionSoundEvent(id, actor.Position));
            }

            if (model is not null && actor.IsDead && !last.IsDead)
            {
                Play(_sounds(model, "dead", false), float.NegativeInfinity, float.PositiveInfinity, actor, into);
            }

            _actors[actor.Id] = new Tracked(actor.ActionSerial, actor.ActionTicks, actor.ReactionSerial, actor.IsDead, sounds);
        }

        /// <summary>
        /// The sounds of the actor's playing action: a presentation's <see cref="ActorSoundState.Cues"/>, else its model
        /// routine's, with the sounds of the shared routines it starts (#804: a chant's circle, a release's flash); null when
        /// no action plays.
        /// </summary>
        private IReadOnlyList<RoutineSoundCue>? ActionSounds(ActorSoundState actor)
        {
            IReadOnlyList<RoutineSoundCue>? own = actor.Cues
                ?? (actor.Model is { } model && actor.Routine is { Length: > 0 } routine ? _sounds(model, routine, actor.OffHand) : null);
            return own != null && _sharedSounds != null && actor.Effects is { Count: > 0 } effects
                ? RoutineSoundCollector.AddSharedSounds(own, effects, _sharedSounds)
                : own;
        }

        /// <summary>
        /// Forgets every actor (#377: the heard character changed). Each session has its own world, so the same server id
        /// there is another object whose action and reaction serials differ: without this the first frame after a switch
        /// took every actor's last action as new and replayed its sounds (a Trust's summon, the last swing).
        /// </summary>
        public void Clear()
        {
            _actors.Clear();
            _tails.Clear();
            _seen.Clear();
            _detached.Clear();
            _holding.Clear();
        }

        /// <summary>
        /// Drops the actors not stepped since the last call; a dropped actor's held sounds stop (it went out of range or out
        /// of sight).
        /// </summary>
        public void Forget(List<ActionSoundEvent> into)
        {
            ArgumentNullException.ThrowIfNull(into);
            if (_actors.Count > _seen.Count)
            {
                var stale = new List<uint>();
                foreach (uint id in _actors.Keys)
                {
                    if (!_seen.Contains(id))
                    {
                        stale.Add(id);
                    }
                }

                foreach (uint id in stale)
                {
                    _actors.Remove(id);
                    _tails.Remove(id);
                    if (_holding.Remove(id)) into.Add(new ActionSoundEvent(0, default, id, Stop: true));
                }
            }

            _seen.Clear();
        }

        private void Play(IReadOnlyList<RoutineSoundCue> cues, float after, float upTo, in ActorSoundState actor, List<ActionSoundEvent> into)
        {
            foreach (RoutineSoundCue cue in cues)
            {
                if (cue.Tick > after && cue.Tick <= upTo && !cue.IsTargetLink)
                {
                    Emit(cue, actor, into);
                }
            }
        }

        /// <summary>Plays one cue at <paramref name="actor"/>; a held cue is held by the actor's action.</summary>
        private void Emit(RoutineSoundCue cue, in ActorSoundState actor, List<ActionSoundEvent> into)
        {
            if (cue.Choices.Count == 0)
            {
                return;
            }

            int id = cue.Choices.Count == 1 ? cue.Choices[0] : cue.Choices[Math.Clamp(_random(cue.Choices.Count), 0, cue.Choices.Count - 1)];
            if (id <= 0)
            {
                return;
            }

            if (cue.Held)
            {
                _holding.Add(actor.Id);
                into.Add(new ActionSoundEvent(id, actor.Position, actor.Id));
            }
            else
            {
                into.Add(new ActionSoundEvent(id, actor.Position));
            }
        }

        /// <summary>An actor as last stepped; <see cref="Sounds"/> are its action's (<see cref="ActionSounds"/>).</summary>
        private readonly record struct Tracked(int ActionSerial, float ActionTicks, int ReactionSerial, bool IsDead, IReadOnlyList<RoutineSoundCue>? Sounds);
    }
}
