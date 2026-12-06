// src/Gordian.Core/Animation/ActionRequest.cs
using System;
using System.Collections.Generic;
using System.Threading;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources.Models;

namespace Gordian.Core.Animation
{
    /// <summary>
    /// How an action picks the motion routine its actor plays.
    /// </summary>
    public enum ActionMotion : byte
    {
        /// <summary>No body motion (the action still delivers its hits).</summary>
        None,

        /// <summary>
        /// A melee swing: one of the actor's standing swing routines <c>ati0</c>-<c>ati9</c> at random, or the moving swing
        /// for the direction it is moving (<c>atf0</c> forward, <c>atb0</c> back, <c>atl0</c> left, <c>atr0</c> right).
        /// </summary>
        Swing,

        /// <summary>A counter-attack: the <c>cni0</c> / <c>cnf0</c> / <c>cnb0</c> / <c>cnl0</c> / <c>cnr0</c> family, else a swing.</summary>
        Counter,

        /// <summary>The routine named by <see cref="ActionRequest.Routine"/> (a chant, a release, an item use).</summary>
        Routine,

        /// <summary>The spell release matching the actor's last chant: <c>ca??</c> -> <c>sh??</c>.</summary>
        CastRelease,

        /// <summary>A job ability gesture: the actor's <c>cm0</c> clip (the stand-in when the ability's presentation plays nothing, #132).</summary>
        Ability,

        /// <summary>Stops the actor's sustained action (a chant or item use that was interrupted).</summary>
        Interrupt,

        /// <summary>
        /// An event gesture (opcodes 0x2C / 0x5B / 0x66): the routine named by <see cref="ActionRequest.Routine"/>, from the
        /// actor's event motion banks first, then its model. It replaces whatever action the actor is playing (retail kills
        /// the last action first, XiEvents OpCodes/0x005B).
        /// </summary>
        EventMotion,

        /// <summary>Stops the event gesture named by <see cref="ActionRequest.Routine"/> (an event's 0x50).</summary>
        EventMotionStop
    }

    /// <summary>
    /// One target result an action shows when its motion reaches the hit (S2C 0x028 target + result).
    /// </summary>
    /// <param name="TargetId">Server id of the target.</param>
    /// <param name="Result">The result as decoded: resolution, hit distortion and knockback (<c>Scale</c>), reaction.</param>
    public readonly record struct ActionHit(uint TargetId, CombatActionResult Result);

    /// <summary>
    /// One motion for an actor, built from an S2C 0x028 action by <c>ActionPlaybackQueue</c> on the network thread and
    /// played by the actor's <see cref="EntityAnimationState"/> on the render thread. The hits are delivered to the targets once,
    /// either when the actor's routine reaches its hit tick or, when the actor is not animated (off screen, no model), by the
    /// queue's fallback timer.
    /// </summary>
    public sealed class ActionRequest
    {
        private int _hitsDelivered;
        private long _acceptedTimestamp;
        private long _startedTimestamp;

        public uint ActorId { get; init; }
        public ActionCategory Category { get; init; }
        public ActionMotion Motion { get; init; }

        /// <summary>The routine to play for <see cref="ActionMotion.Routine"/> (the 0x028 <c>cmd_arg</c> FourCC, e.g. <c>cabk</c>).</summary>
        public string Routine { get; init; } = string.Empty;

        /// <summary>The result's <c>sub_kind</c> (for a basic attack: 0 main hand, 1 off hand, 2/3 kicks, 4 throw).</summary>
        public ushort SubKind { get; init; }

        public IReadOnlyList<ActionHit> Hits { get; init; } = Array.Empty<ActionHit>();

        /// <summary>
        /// The action's presentation DAT (a weapon skill, monster move, job ability or spell, #132), or null: its <c>main</c>
        /// routine replaces the stand-in <see cref="Motion"/> when it plays a clip on the actor, and the renderer plays its
        /// particle effects.
        /// </summary>
        public ActionAsset? Asset { get; init; }

        /// <summary>
        /// The target of a request without hits (an S2C 0x03A magic scheduler, #311): where target-side effects play when
        /// no result names one. 0 for none.
        /// </summary>
        public uint TargetId { get; init; }

        /// <summary>The server id of the first target the action shows a result on (where target-side effects play), or 0.</summary>
        public uint PrimaryTargetId => Hits.Count > 0 ? Hits[0].TargetId : TargetId;

        /// <summary>
        /// Whether the action shows results on more than one target: its presentation then starts its target stages without
        /// waiting on the actor's release (<see cref="EventMotionBank.BuildOnModel"/>'s <c>severalTargets</c>, #772).
        /// </summary>
        public bool HasSeveralTargets => Hits.Count > 1;

        /// <summary><see cref="System.Diagnostics.Stopwatch"/> timestamp the request was built at.</summary>
        public long ReceivedTimestamp { get; init; }

        /// <summary>
        /// A control lock the client holds for this action from its start for this many 60 Hz ticks, on top of any its routine
        /// carries (op 0x2E), or 0. Its source is <see cref="ActionFreezeSource.Held"/>, which no option lifts. The chocobo
        /// dig's <c>chor</c> carries no op 0x2E (<c>ROM/90/14</c>, <c>ROM/169/11</c>), yet retail freezes the rider for the
        /// whole dig, as for a job ability (#540 rounds 3-4).
        /// </summary>
        public int ControlLockTicks { get; init; }

        /// <summary>
        /// Whether the action keeps the body while the actor moves, as an action presentation does, instead of giving way to
        /// the walk or run. The chocobo dig sets it on the rider and on the chocobo: a run in the frame before the freeze
        /// lands would otherwise cut the dig short (#540 rounds 3-4).
        /// </summary>
        public bool KeepsBodyWhileMoving { get; init; }

        /// <summary>
        /// Whether the action is a KO'd character accepting a Raise (<see cref="CombatActionRecord.IsRaiseAccept"/>, #812). It
        /// plays while its actor lies dead, where every other action waits for it to be alive, and its presentation plays on
        /// the character as on its own target (<see cref="EventMotionBank.BuildOnModel"/>'s <c>onItself</c>), so the
        /// presentation's op 0x09 <c>stnd</c> stands it up before the server's status says it is alive (retail client on
        /// LandSandBoat, 2026-12-05).
        /// </summary>
        public bool IsRaiseAccept { get; init; }

        /// <summary>
        /// The presentation's <c>main</c> on <paramref name="model"/> as this action plays it: on one target, on several
        /// (<see cref="HasSeveralTargets"/>) or on itself (<see cref="IsRaiseAccept"/>), from <see cref="EventMotionBank.BuildOnModel"/>.
        /// The body plays it, and the effect and sound trackers match the playing routine against it by reference, so they
        /// all take it from here. Null without a presentation.
        /// </summary>
        public MotionRoutine? PresentationOn(EntityModel model) =>
            Asset?.Motion?.BuildOnModel(model, ActionAsset.MainRoutine, HasSeveralTargets, IsRaiseAccept);

        /// <summary>
        /// The effects <see cref="PresentationOn"/>'s routine starts on <paramref name="model"/> (<see cref="EventMotionBank.GetEffectsOnModel"/>).
        /// An action on itself starts the same ones as on one target: its view changes only the body's links.
        /// </summary>
        public IReadOnlyList<RoutineEffectCue> PresentationEffectsOn(EntityModel model) =>
            Asset?.Motion?.GetEffectsOnModel(model, ActionAsset.MainRoutine, HasSeveralTargets) ?? Array.Empty<RoutineEffectCue>();

        /// <summary>
        /// The sounds <see cref="PresentationOn"/>'s routine plays on <paramref name="model"/>, its audio generators included
        /// (<see cref="ActionAsset.GetSoundsOnModel"/>); for an action on itself the same as on one target.
        /// </summary>
        public IReadOnlyList<RoutineSoundCue> PresentationSoundsOn(EntityModel model) =>
            Asset?.GetSoundsOnModel(model, HasSeveralTargets) ?? Array.Empty<RoutineSoundCue>();

        /// <summary>Where the hits go; null for a request that only moves its actor.</summary>
        public IActionHitSink? Sink { get; init; }

        /// <summary>
        /// <see cref="System.Diagnostics.Stopwatch"/> timestamp the actor's animation state took the request into its queue (it is
        /// being animated and will play it), or 0 before.
        /// </summary>
        public long AcceptedTimestamp => Interlocked.Read(ref _acceptedTimestamp);

        /// <summary><see cref="System.Diagnostics.Stopwatch"/> timestamp the actor started the motion, or 0 while it waits.</summary>
        public long StartedTimestamp => Interlocked.Read(ref _startedTimestamp);

        /// <summary>Ticks (60 Hz) from the start of the motion to its hit, set when the actor starts it (-1 while unknown).</summary>
        public int HitTick { get; private set; } = -1;

        public bool HitsDelivered => Volatile.Read(ref _hitsDelivered) != 0;

        /// <summary>
        /// Whether the actor's body motion ended before the routine's hit tick (a presentation whose result shows after its
        /// last clip, e.g. a spell's <c>mdam</c> long after the release): the queue then shows the hits at the hit tick itself.
        /// </summary>
        public bool HitsDetached => Volatile.Read(ref _hitsDetached) != 0;

        private int _hitsDetached;

        /// <summary>Hands the hits to the queue's timer (see <see cref="HitsDetached"/>).</summary>
        public void DetachHits() => Interlocked.Exchange(ref _hitsDetached, 1);

        /// <summary>Records that the actor's animation state took the request into its queue.</summary>
        public void MarkAccepted(long timestamp) => Interlocked.CompareExchange(ref _acceptedTimestamp, timestamp, 0);

        /// <summary>Records that the actor started playing the request, and when its routine lands the hit.</summary>
        public void MarkStarted(long timestamp, int hitTick)
        {
            HitTick = hitTick;
            Interlocked.Exchange(ref _startedTimestamp, timestamp);
        }

        /// <summary>Delivers the hits to their targets, once.</summary>
        public void DeliverHits()
        {
            if (Interlocked.Exchange(ref _hitsDelivered, 1) != 0) return;
            if (Hits.Count > 0) Sink?.DeliverHits(this);
        }
    }

    /// <summary>Receives an action's hits when its motion lands them.</summary>
    public interface IActionHitSink
    {
        void DeliverHits(ActionRequest request);
    }

    /// <summary>
    /// A reaction for a target to play when an action's hit lands on it.
    /// </summary>
    /// <param name="Resolution">Hit, miss, guard, parry, block (or evade).</param>
    /// <param name="Distortion">Hit distortion amount (0, 0.25, 0.5 or 1) from the low two bits of the result's <c>scale</c>.</param>
    /// <param name="KnockbackLevel">Knockback level 0-7 from the upper three bits of <c>scale</c>.</param>
    /// <param name="FromFront">Whether the attacker stands in front of the target (front vs back damage pose).</param>
    /// <param name="ReactKind">The result's reaction (spikes, counter).</param>
    /// <param name="AttackerId">Server id of the actor.</param>
    /// <param name="PushDirectionX">Ground-plane (X, Z) unit vector pushing the target away from the attacker (for knockback).</param>
    /// <param name="PushDirectionZ">See <paramref name="PushDirectionX"/>.</param>
    /// <param name="Timestamp"><see cref="System.Diagnostics.Stopwatch"/> timestamp the hit landed at.</param>
    /// <param name="Result">The whole result (#328: the shared hit routines choose their sounds by its fields).</param>
    /// <param name="Category">The action's category (a melee hit runs the shared <c>dada</c> routines).</param>
    public readonly record struct HitReaction(
        ActionResolution Resolution,
        float Distortion,
        byte KnockbackLevel,
        bool FromFront,
        ActionReactKind ReactKind,
        uint AttackerId,
        float PushDirectionX,
        float PushDirectionZ,
        long Timestamp,
        CombatActionResult Result = default,
        ActionCategory Category = default);
}
