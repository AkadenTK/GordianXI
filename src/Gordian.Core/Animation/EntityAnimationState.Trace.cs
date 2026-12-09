// src/Gordian.Core/Animation/EntityAnimationState.Trace.cs
using System;
using Gordian.Core.Resources.Models;

namespace Gordian.Core.Animation
{
    /// <summary>What happened to a motion on an entity's body (<see cref="MotionTrace"/>).</summary>
    public enum MotionTraceKind : byte
    {
        /// <summary>The body started the motion.</summary>
        Started,

        /// <summary>The motion left the body.</summary>
        Ended,

        /// <summary>A looping motion finished a cycle.</summary>
        Looped,
    }

    /// <summary>Why a motion left the body.</summary>
    public enum MotionEndReason : byte
    {
        /// <summary>It played to its end.</summary>
        Finished,

        /// <summary>Another motion took the body.</summary>
        Replaced,

        /// <summary>It was stopped: a stop request, an interrupt, a move, a death or a new model.</summary>
        Stopped,
    }

    /// <summary>
    /// One change of the motion an entity's body plays, as the cutscene capture's timeline records it (the Engine's
    /// <c>CaptureTimeline</c>). Times are in 60 Hz routine ticks of the motion's own clock.
    /// </summary>
    /// <param name="Kind">Start, end or a finished loop.</param>
    /// <param name="Routine">
    /// The four-character name: a motion routine's name as the DAT spells it, or a stance clip's. GordianXI joins a stance's
    /// body-region clips (<c>idl0</c>, <c>idl1</c>, <c>idl2</c>) into one clip named by the three-letter stem (<c>idl</c>); such
    /// a joined clip is reported as the stem plus <c>0</c>, the DAT's first body-region part (derived, see
    /// <c>docs/events/capture-mode.md</c>).
    /// </param>
    /// <param name="Loops">Whether the motion loops until something replaces or stops it.</param>
    /// <param name="LengthTicks">The routine's length (<see cref="EntityAnimationState.OnePassTicks"/>), or the clip's; 0 when unknown.</param>
    /// <param name="CycleTicks">For a looping motion, the length of one cycle of its looping clip; 0 otherwise.</param>
    /// <param name="ElapsedTicks">On <see cref="MotionTraceKind.Started"/>, how far into the motion the body already is (non-zero only for the snapshot taken when tracing begins).</param>
    /// <param name="LoopEndTicks">
    /// On <see cref="MotionTraceKind.Looped"/>, the motion clock at the loop's end, from the motion's start; on the snapshot
    /// taken when tracing begins, that of the last loop already completed (0: none).
    /// </param>
    /// <param name="Count">On <see cref="MotionTraceKind.Looped"/> (and the snapshot), the cycles completed since the motion started.</param>
    /// <param name="Why">On <see cref="MotionTraceKind.Ended"/>, why it ended.</param>
    public readonly record struct MotionTrace(
        MotionTraceKind Kind,
        string Routine,
        bool Loops,
        int LengthTicks,
        int CycleTicks,
        int ElapsedTicks,
        int LoopEndTicks,
        int Count,
        MotionEndReason Why);

    /// <summary>
    /// The motion trace (cutscene capture, see <c>docs/events/capture-mode.md</c>): while a sink is attached, every start,
    /// end and finished loop of the body's motion is reported as it happens, on the thread that advances the animation
    /// (the renderer's). Actions report from <see cref="StartAction"/> and <c>EndAction</c>, so two in one frame are both
    /// seen; the stance and locomotion clips are compared after each advance. Nothing runs while no sink is attached.
    /// </summary>
    public sealed partial class EntityAnimationState
    {
        /// <summary>The sink the trace reports to, or null (no tracing).</summary>
        internal Action<MotionTrace>? Trace { get; private set; }

        /// <summary>The routine the trace last reported started and not yet ended.</summary>
        private MotionRoutine? _traceRoutine;

        /// <summary>The routine's looping clip, for the cycle count; null when it does not loop.</summary>
        private AnimationClip? _traceLoopClip;

        /// <summary>The stance / locomotion clip the trace last reported started and not yet ended.</summary>
        private AnimationClip? _traceClip;

        /// <summary>The traced clip's elapsed time after the last advance (a drop means it restarted).</summary>
        private float _traceClipElapsed;

        /// <summary>Loops the traced motion has completed so far.</summary>
        private int _traceLoopCount;

        /// <summary>
        /// Starts tracing into <paramref name="sink"/> and returns the motion the body plays now (a
        /// <see cref="MotionTraceKind.Started"/> record whose <see cref="MotionTrace.ElapsedTicks"/> says how far in it is), or
        /// null when it plays none. Call on the thread that advances the animation.
        /// </summary>
        internal MotionTrace? AttachTrace(Action<MotionTrace> sink)
        {
            ArgumentNullException.ThrowIfNull(sink);
            Trace = sink;
            _traceRoutine = null;
            _traceLoopClip = null;
            _traceClip = null;
            _traceLoopCount = 0;
            if (ActiveRoutine is { } routine && _lastModel is { } model)
            {
                _traceRoutine = routine;
                _traceLoopClip = LoopingClipOf(model, routine);
                _traceLoopCount = CompletedRoutineLoops(routine);
                var started = RoutineStarted(routine, (int)MathF.Floor(_actionTicks));
                return _traceLoopCount == 0 ? started
                    : started with { Count = _traceLoopCount, LoopEndTicks = routine.Segments[^1].StartTick + _traceLoopCount * started.CycleTicks };
            }
            if (CurrentClip is { } clip)
            {
                _traceClip = clip;
                _traceClipElapsed = ElapsedSeconds;
                bool loops = LoopsCurrentClip;
                _traceLoopCount = loops ? CompletedClipLoops(clip, ElapsedSeconds) : 0;
                var started = ClipStarted(clip, loops, (int)MathF.Floor(ElapsedSeconds * RoutineTicksPerSecond));
                return started with { Count = _traceLoopCount, LoopEndTicks = _traceLoopCount * started.CycleTicks };
            }
            return null;
        }

        /// <summary>Stops tracing.</summary>
        internal void DetachTrace()
        {
            Trace = null;
            _traceRoutine = null;
            _traceLoopClip = null;
            _traceClip = null;
        }

        /// <summary>
        /// The routine of an event gesture waiting to start (queued behind the body, or not yet taken in), or null. An
        /// event gesture on an entity the renderer does not advance (off screen) waits here until it is drawn again.
        /// </summary>
        internal string? PendingEventMotion
        {
            get
            {
                foreach (var queued in _queuedActions)
                {
                    if (queued.Motion == ActionMotion.EventMotion) return queued.Routine;
                }
                foreach (var incoming in _incomingActions)
                {
                    if (incoming.Motion == ActionMotion.EventMotion) return incoming.Routine;
                }
                return null;
            }
        }

        /// <summary>The routine <paramref name="routine"/> is about to start on the body (<see cref="StartAction"/>).</summary>
        private void TraceActionStarting(EntityModel model, MotionRoutine routine)
        {
            if (Trace is not { } sink) return;
            if (_traceRoutine != null) TraceActionEnded(MotionEndReason.Replaced);
            if (_traceClip is { } clip)
            {
                sink(Ended(clip.Name, MotionEndReason.Replaced));
                _traceClip = null;
            }
            _traceRoutine = routine;
            _traceLoopClip = LoopingClipOf(model, routine);
            _traceLoopCount = 0;
            sink(RoutineStarted(routine, 0));
        }

        /// <summary>The traced routine left the body for <paramref name="why"/>.</summary>
        private void TraceActionEnded(MotionEndReason why)
        {
            if (Trace is not { } sink || _traceRoutine is not { } routine) return;
            _traceRoutine = null;
            _traceLoopClip = null;
            sink(Ended(routine.Name, why));
        }

        /// <summary>After an advance: a finished loop of the playing motion, or a stance clip that changed or restarted.</summary>
        private void TraceAfterAdvance()
        {
            if (Trace is not { } sink) return;
            if (ActiveRoutine is { } routine)
            {
                if (!ReferenceEquals(routine, _traceRoutine) || _traceLoopClip == null) return;
                int loops = CompletedRoutineLoops(routine);
                if (loops > _traceLoopCount)
                {
                    _traceLoopCount = loops;
                    var last = routine.Segments[^1];
                    int cycle = CycleTicks(_traceLoopClip, last.Speed);
                    sink(new MotionTrace(MotionTraceKind.Looped, routine.Name, true, OnePassTicks(routine), cycle, 0,
                        last.StartTick + loops * cycle, loops, default));
                }
                return;
            }

            var clip = CurrentClip;
            var previous = _traceClip;
            bool restarted = clip != null && ReferenceEquals(clip, previous) && ElapsedSeconds + 0.0001f < _traceClipElapsed;
            if (!ReferenceEquals(clip, previous) || restarted)
            {
                if (previous != null)
                {
                    bool played = previous.DurationSeconds > 0f && _traceClipElapsed >= previous.DurationSeconds && _traceLoopCount == 0;
                    sink(Ended(previous.Name, played ? MotionEndReason.Finished : MotionEndReason.Replaced));
                }
                _traceClip = clip;
                _traceLoopCount = 0;
                if (clip != null) sink(ClipStarted(clip, LoopsCurrentClip, 0));
            }
            if (clip == null) return;
            _traceClipElapsed = ElapsedSeconds;
            if (!LoopsCurrentClip) return;
            int done = CompletedClipLoops(clip, ElapsedSeconds);
            if (done > _traceLoopCount)
            {
                _traceLoopCount = done;
                int cycle = CycleTicks(clip, 1f);
                sink(new MotionTrace(MotionTraceKind.Looped, TraceName(clip.Name), true, cycle, cycle, 0, done * cycle, done, default));
            }
        }

        private MotionTrace RoutineStarted(MotionRoutine routine, int elapsedTicks)
        {
            int cycle = _traceLoopClip != null ? CycleTicks(_traceLoopClip, routine.Segments[^1].Speed) : 0;
            return new MotionTrace(MotionTraceKind.Started, routine.Name, _traceLoopClip != null, OnePassTicks(routine), cycle,
                elapsedTicks, 0, 0, default);
        }

        private static MotionTrace ClipStarted(AnimationClip clip, bool loops, int elapsedTicks)
        {
            int length = CycleTicks(clip, 1f);
            return new MotionTrace(MotionTraceKind.Started, TraceName(clip.Name), loops, length, loops ? length : 0, elapsedTicks, 0, 0, default);
        }

        private static MotionTrace Ended(string name, MotionEndReason why) =>
            new(MotionTraceKind.Ended, TraceName(name), false, 0, 0, 0, 0, 0, why);

        /// <summary>
        /// The clip a routine loops until replaced or for a chant's length (its last step: loop count 0 or a sustained count),
        /// resolved as <c>EnterSegment</c> resolves it; null when the routine plays once.
        /// </summary>
        private AnimationClip? LoopingClipOf(EntityModel model, MotionRoutine routine)
        {
            if (routine.Segments.Count == 0) return null;
            var last = routine.Segments[^1];
            if (last.Loops == 1) return null;
            if (_actionBank != null && _actionBank.Clips.TryGetValue(last.ClipName, out var bankClip)) return bankClip;
            return model.Animations.TryGetValue(last.ClipName, out var clip) ? clip : null;
        }

        /// <summary>Cycles of the routine's looping clip completed so far (0 before its last step).</summary>
        private int CompletedRoutineLoops(MotionRoutine routine)
        {
            if (_traceLoopClip is not { DurationSeconds: > 0.0001f } clip || routine.Segments.Count == 0) return 0;
            var last = routine.Segments[^1];
            float clipSeconds = (_actionTicks - last.StartTick) / RoutineTicksPerSecond * last.Speed;
            return clipSeconds <= 0f ? 0 : (int)MathF.Floor(clipSeconds / clip.DurationSeconds + 0.0001f);
        }

        private static int CompletedClipLoops(AnimationClip clip, float elapsedSeconds) =>
            clip.DurationSeconds > 0.0001f ? (int)MathF.Floor(elapsedSeconds / clip.DurationSeconds + 0.0001f) : 0;

        /// <summary>A clip's cycle in 60 Hz ticks at <paramref name="speed"/>.</summary>
        private static int CycleTicks(AnimationClip clip, float speed) =>
            (int)MathF.Round(clip.DurationSeconds * RoutineTicksPerSecond / (speed > 0f ? speed : 1f));

        /// <summary>A joined stance clip's stem (<c>idl</c>) as the DAT's first body-region part (<c>idl0</c>); other names as they are.</summary>
        internal static string TraceName(string name) => name.Length == 3 ? name + "0" : name;
    }
}
