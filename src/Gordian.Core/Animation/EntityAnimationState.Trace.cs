// src/Gordian.Core/Animation/EntityAnimationState.Trace.cs
using System;
using System.Collections.Generic;
using Gordian.Core.Resources.Models;

namespace Gordian.Core.Animation
{
    /// <summary>What happened on an entity's body (<see cref="MotionTrace"/>).</summary>
    public enum MotionTraceKind : byte
    {
        /// <summary>It started.</summary>
        Started,

        /// <summary>It ended.</summary>
        Ended,

        /// <summary>A looping clip finished a cycle.</summary>
        Looped,
    }

    /// <summary>Which side of a motion a trace is about (the cutscene capture spec's <c>routine</c> and <c>clip</c> kinds).</summary>
    public enum MotionTracePart : byte
    {
        /// <summary>
        /// A motion routine the script or server asked for (<c>tlk0</c>, <c>oro1</c>, <c>kesu</c>): from the body starting it
        /// until it finishes. A routine that plays once ends when the body returns to its stance; one whose last clip loops
        /// until replaced (<c>tlk0</c>) or for a chant's length ends when its one pass is over, its clip looping on.
        /// </summary>
        Routine,

        /// <summary>A body animation from the DATs (<c>idl0</c>, <c>or20</c>): a routine's step, or the stance by itself.</summary>
        Clip,
    }

    /// <summary>Why a routine or clip ended.</summary>
    public enum MotionEndReason : byte
    {
        /// <summary>It played to its end.</summary>
        Finished,

        /// <summary>Another routine or clip took the body.</summary>
        Replaced,

        /// <summary>It was stopped: a stop request, an interrupt, a move, a death or a new model.</summary>
        Stopped,
    }

    /// <summary>
    /// One change on an entity's body, as the cutscene capture's timeline records it (the Engine's <c>CaptureTimeline</c>).
    /// Times are 60 Hz ticks on the body's own clock.
    /// </summary>
    /// <param name="Kind">Start, end or a finished loop.</param>
    /// <param name="Part">A routine or a clip.</param>
    /// <param name="Name">
    /// The four-character name: a routine's as the DAT spells it, a clip's by its part-0 DAT name. GordianXI joins a clip's
    /// body-region parts (<c>idl0</c>, <c>idl1</c>, <c>idl2</c>; <c>or20</c>-<c>or22</c>) into one clip named by the stem
    /// (<c>idl</c>, <c>or2</c>); such a joined clip is reported as the stem plus <c>0</c>, the DAT's part 0 (see
    /// <c>docs/events/capture-mode.md</c>).
    /// </param>
    /// <param name="Parent">For a clip a routine plays, that routine's name; null for the stance by itself.</param>
    /// <param name="Loops">For a clip, whether it loops (until replaced, or a set number of times); false for a routine.</param>
    /// <param name="LengthTicks">A routine's length (<see cref="EntityAnimationState.OnePassTicks"/>), or one pass of a clip; 0 when unknown.</param>
    /// <param name="ElapsedTicks">On the snapshot taken when tracing begins, how far into it the body is; 0 otherwise.</param>
    /// <param name="LoopEndTicks">
    /// For a clip on <see cref="MotionTraceKind.Looped"/>, the clip's clock at the loop's end, from the clip's start; on the
    /// snapshot, that of the last loop already completed (0: none).
    /// </param>
    /// <param name="Count">On <see cref="MotionTraceKind.Looped"/> (and the snapshot), the cycles completed since the clip started.</param>
    /// <param name="Why">On <see cref="MotionTraceKind.Ended"/>, why it ended.</param>
    public readonly record struct MotionTrace(
        MotionTraceKind Kind,
        MotionTracePart Part,
        string Name,
        string? Parent,
        bool Loops,
        int LengthTicks,
        int ElapsedTicks,
        int LoopEndTicks,
        int Count,
        MotionEndReason Why);

    /// <summary>
    /// The motion trace (cutscene capture, see <c>docs/events/capture-mode.md</c>): while a sink is attached, every start and
    /// end of the body's routines and clips, and every finished loop of a looping clip, is reported as it happens, on the
    /// thread that advances the animation (the renderer's). Routines report from <see cref="StartAction"/> and
    /// <c>EndAction</c>, a routine's clips from <c>EnterSegment</c>, so several in one frame are all seen; a clip playing to
    /// its end, a loop, a routine's one pass and the stance clip are checked after each advance. Nothing runs while no sink
    /// is attached.
    /// </summary>
    public sealed partial class EntityAnimationState
    {
        /// <summary>The sink the trace reports to, or null (no tracing).</summary>
        internal Action<MotionTrace>? Trace { get; private set; }

        /// <summary>The routine the trace reported started and not yet ended.</summary>
        private MotionRoutine? _traceRoutine;

        /// <summary>The clip the trace reported started and not yet ended (it may have finished and hold its last pose).</summary>
        private AnimationClip? _traceClip;

        /// <summary>The routine that plays <see cref="_traceClip"/>, or null for the stance.</summary>
        private string? _traceClipParent;

        /// <summary>Whether the traced clip loops, its speed (for the cycle in ticks), and whether it already finished.</summary>
        private bool _traceClipLoops;
        private float _traceClipSpeed = 1f;
        private bool _traceClipFinished;

        /// <summary>The traced clip's elapsed time after the last advance (a drop means it restarted).</summary>
        private float _traceClipElapsed;

        /// <summary>Loops the traced clip has completed so far.</summary>
        private int _traceLoopCount;

        /// <summary>
        /// Starts tracing into <paramref name="sink"/> and returns what the body plays now: the running routine and the clip,
        /// as <see cref="MotionTraceKind.Started"/> records whose <see cref="MotionTrace.ElapsedTicks"/> say how far in they
        /// are. Call on the thread that advances the animation.
        /// </summary>
        internal IReadOnlyList<MotionTrace> AttachTrace(Action<MotionTrace> sink)
        {
            ArgumentNullException.ThrowIfNull(sink);
            Trace = sink;
            _traceRoutine = null;
            _traceClip = null;
            var now = new List<MotionTrace>(2);
            if (ActiveRoutine is { } routine && !RoutinePassOver(routine))
            {
                _traceRoutine = routine;
                now.Add(RoutineRecord(MotionTraceKind.Started, routine) with { ElapsedTicks = (int)MathF.Floor(_actionTicks) });
            }
            if (CurrentClip is { } clip)
            {
                bool inAction = ActiveRoutine != null && _segmentIndex >= 0;
                float speed = inAction ? ActiveRoutine!.Segments[_segmentIndex].Speed : 1f;
                BeginClip(clip, inAction ? ActiveRoutine!.Name : null, LoopsCurrentClip, speed);
                _traceClipElapsed = ElapsedSeconds;
                _traceClipFinished = !_traceClipLoops && ClipPlayedThrough(clip, ElapsedSeconds);
                _traceLoopCount = _traceClipLoops ? CompletedLoops(clip, ElapsedSeconds) : 0;
                if (!_traceClipFinished)
                {
                    int cycle = CycleTicks(clip, speed);
                    now.Add(ClipRecord(MotionTraceKind.Started) with
                    {
                        ElapsedTicks = (int)MathF.Floor(ElapsedSeconds * RoutineTicksPerSecond / speed),
                        Count = _traceLoopCount,
                        LoopEndTicks = _traceLoopCount * cycle,
                    });
                }
            }
            return now;
        }

        /// <summary>Stops tracing.</summary>
        internal void DetachTrace()
        {
            Trace = null;
            _traceRoutine = null;
            _traceClip = null;
        }

        /// <summary>
        /// The routine of an event gesture asked for but not started yet (queued behind the body, or not yet taken in), or
        /// null. An event gesture on an entity the renderer does not advance (off screen) waits here until it is drawn again.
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

        /// <summary><paramref name="routine"/> is about to start on the body (<see cref="StartAction"/>): its clips follow.</summary>
        private void TraceActionStarting(EntityModel model, MotionRoutine routine)
        {
            if (Trace is not { } sink) return;
            if (_traceRoutine != null) TraceActionEnded(MotionEndReason.Replaced);
            _traceRoutine = routine;
            sink(RoutineRecord(MotionTraceKind.Started, routine));
        }

        /// <summary>The routine left the body for <paramref name="why"/> (<c>EndAction</c>, or a work schedule starting over).</summary>
        private void TraceActionEnded(MotionEndReason why)
        {
            if (Trace is not { } sink) return;
            // The routine's clip goes with it: played through on this same advance, or the next routine's clip or the stance
            // replaces it, or the stop ends it.
            if (_traceClipParent != null && _traceClip is { } clip && !_traceClipLoops && !_traceClipFinished
                && ReferenceEquals(clip, CurrentClip) && ClipPlayedThrough(clip, ElapsedSeconds))
            {
                _traceClipFinished = true;
                sink(ClipRecord(MotionTraceKind.Ended) with { Why = MotionEndReason.Finished });
            }
            if (_traceClipParent != null && why == MotionEndReason.Stopped) EndClip(MotionEndReason.Stopped);
            if (_traceRoutine is not { } routine) return;
            _traceRoutine = null;
            sink(RoutineRecord(MotionTraceKind.Ended, routine) with { Why = why });
        }

        /// <summary>A routine's step started its clip (<c>EnterSegment</c>).</summary>
        private void TraceClipEntered(AnimationClip clip, MotionSegment segment)
        {
            if (Trace is not { } sink) return;
            EndClip(MotionEndReason.Replaced);
            BeginClip(clip, ActiveRoutine?.Name, segment.Loops != 1, segment.Speed);
            _traceClipElapsed = 0f;
            sink(ClipRecord(MotionTraceKind.Started));
        }

        /// <summary>
        /// After an advance: a clip that played to its end, a finished loop, a routine whose one pass is over, and a stance clip
        /// that changed or restarted.
        /// </summary>
        private void TraceAfterAdvance()
        {
            if (Trace is not { } sink) return;
            if (_traceRoutine is { } routine && ReferenceEquals(routine, ActiveRoutine) && RoutinePassOver(routine))
            {
                // A routine whose last clip loops on (tlk0) or a chant: its one pass is over, the clip carries on.
                _traceRoutine = null;
                sink(RoutineRecord(MotionTraceKind.Ended, routine) with { Why = MotionEndReason.Finished });
            }

            var clip = CurrentClip;
            if (ActiveRoutine == null)
            {
                // The stance (or a transition) by itself: a new clip, or the same one started again.
                bool restarted = clip != null && ReferenceEquals(clip, _traceClip) && ElapsedSeconds + 0.0001f < _traceClipElapsed;
                if (!ReferenceEquals(clip, _traceClip) || restarted || (_traceClipParent != null && clip != null))
                {
                    EndClip(MotionEndReason.Replaced);
                    if (clip != null)
                    {
                        BeginClip(clip, null, LoopsCurrentClip, 1f);
                        sink(ClipRecord(MotionTraceKind.Started));
                    }
                }
            }
            if (_traceClip is not { } traced || !ReferenceEquals(traced, clip)) return;
            _traceClipElapsed = ElapsedSeconds;
            if (!_traceClipLoops)
            {
                if (_traceClipFinished || !ClipPlayedThrough(traced, ElapsedSeconds)) return;
                // Played through: it holds its last pose until something replaces it, which is no longer this clip playing.
                _traceClipFinished = true;
                sink(ClipRecord(MotionTraceKind.Ended) with { Why = MotionEndReason.Finished });
                return;
            }
            int done = CompletedLoops(traced, ElapsedSeconds);
            if (done <= _traceLoopCount) return;
            _traceLoopCount = done;
            sink(ClipRecord(MotionTraceKind.Looped) with { Count = done, LoopEndTicks = done * CycleTicks(traced, _traceClipSpeed) });
        }

        private void BeginClip(AnimationClip clip, string? parent, bool loops, float speed)
        {
            _traceClip = clip;
            _traceClipParent = parent;
            _traceClipLoops = loops;
            _traceClipSpeed = speed > 0f ? speed : 1f;
            _traceClipFinished = false;
            _traceLoopCount = 0;
        }

        /// <summary>The traced clip ended for <paramref name="why"/>, unless it already finished.</summary>
        private void EndClip(MotionEndReason why)
        {
            if (Trace is not { } sink || _traceClip == null) return;
            if (!_traceClipFinished) sink(ClipRecord(MotionTraceKind.Ended) with { Why = why });
            _traceClip = null;
            _traceClipParent = null;
        }

        /// <summary>Whether a routine that holds or loops its last clip has played its one pass (it ends there; the clip goes on).</summary>
        private bool RoutinePassOver(MotionRoutine routine) =>
            (routine.HoldsLastClip || routine.IsSustained) && _actionTicks >= OnePassTicks(routine);

        private MotionTrace RoutineRecord(MotionTraceKind kind, MotionRoutine routine) =>
            new(kind, MotionTracePart.Routine, routine.Name, null, false, OnePassTicks(routine), 0, 0, 0, default);

        private MotionTrace ClipRecord(MotionTraceKind kind) =>
            new(kind, MotionTracePart.Clip, TraceName(_traceClip!.Name), _traceClipParent, _traceClipLoops,
                CycleTicks(_traceClip, _traceClipSpeed), 0, 0, 0, default);

        private static bool ClipPlayedThrough(AnimationClip clip, float elapsedSeconds) =>
            clip.DurationSeconds > 0.0001f && elapsedSeconds >= clip.DurationSeconds - 0.0001f;

        private static int CompletedLoops(AnimationClip clip, float elapsedSeconds) =>
            clip.DurationSeconds > 0.0001f ? (int)MathF.Floor(elapsedSeconds / clip.DurationSeconds + 0.0001f) : 0;

        /// <summary>One pass of a clip in 60 Hz ticks at <paramref name="speed"/>.</summary>
        private static int CycleTicks(AnimationClip clip, float speed) =>
            (int)MathF.Round(clip.DurationSeconds * RoutineTicksPerSecond / (speed > 0f ? speed : 1f));

        /// <summary>A joined clip's stem (<c>idl</c>, <c>or2</c>) as the DAT's part 0 (<c>idl0</c>, <c>or20</c>); other names as they are.</summary>
        internal static string TraceName(string name) => name.Length == 3 ? name + "0" : name;
    }
}
