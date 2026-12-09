// src/Gordian.Engine/Capture/GameFrameClock.cs
using System;
using System.Diagnostics;
using System.Threading;

namespace Gordian.Engine.Capture
{
    /// <summary>
    /// The capture mode's game clock (<c>docs/events/capture-mode.md</c>), stepped the way the retail client was measured to
    /// step its own (cutscene capture spec, "Frame rate": 7,649 updates of a 4.5-minute event, reproduced to 99.5%). Each
    /// presented frame advances the game (event VM, animation, event camera, fades, actor effects) by a whole number of 60 Hz
    /// frames: the mean of the four previous frame durations (present to present, the frame being stepped not included)
    /// times 60, truncated, at least <see cref="MinStepFrames"/>. Nothing is carried, so the game falls behind real time
    /// whenever frames run long, and one long frame raises the step of the next four: a 200 ms hitch gives four steps of 4.
    /// </summary>
    public sealed class GameFrameClock
    {
        /// <summary>The 60 Hz frames a presented frame steps at least (30 fps; a step of 1 was never seen on retail).</summary>
        public const int MinStepFrames = 2;

        /// <summary>The most one frame steps (ten seconds): a longer stall is not caught up.</summary>
        public const int MaxStepFrames = 600;

        /// <summary>Frame durations the step is the mean of.</summary>
        public const int StepWindow = 4;

        private readonly double[] _durations = new double[StepWindow];
        private int _count;
        private int _next;
        private long _lastFrameEnd;
        private long _totalFrames;

        /// <summary>Creates a clock reading <paramref name="startSeconds"/> (seconds on the wall clock's scale).</summary>
        public GameFrameClock(double startSeconds)
        {
            StartSeconds = startSeconds;
        }

        /// <summary>The wall-clock seconds the clock started at.</summary>
        public double StartSeconds { get; }

        /// <summary>The 60 Hz frames stepped so far.</summary>
        public long TotalFrames => Interlocked.Read(ref _totalFrames);

        /// <summary>The clock now, in seconds on the wall clock's scale: the start plus the frames stepped.</summary>
        public double Seconds => StartSeconds + TotalFrames / 60.0;

        /// <summary>The clock now in <see cref="Stopwatch"/> ticks (rounded up to a whole tick).</summary>
        public long Timestamp => (long)Math.Ceiling(Seconds * Stopwatch.Frequency);

        /// <summary>
        /// A frame ended at <paramref name="timestamp"/> (<see cref="Stopwatch"/> ticks: its present): its duration, from the
        /// previous frame's end, joins the window the next steps are the mean of.
        /// </summary>
        public void NoteFrameEnd(long timestamp)
        {
            if (_lastFrameEnd != 0 && timestamp > _lastFrameEnd)
            {
                _durations[_next] = (timestamp - _lastFrameEnd) / (double)Stopwatch.Frequency;
                _next = (_next + 1) % StepWindow;
                _count = Math.Min(_count + 1, StepWindow);
            }
            _lastFrameEnd = timestamp;
        }

        /// <summary>
        /// Steps the clock for the frame starting now and returns the 60 Hz frames it advanced: the mean of the last four
        /// frame durations (fewer at the start, <see cref="MinStepFrames"/> with none) times 60, truncated, at least
        /// <see cref="MinStepFrames"/>, at most <see cref="MaxStepFrames"/>.
        /// </summary>
        public int Step()
        {
            int frames = MinStepFrames;
            if (_count > 0)
            {
                double sum = 0;
                for (int i = 0; i < _count; i++) sum += _durations[i];
                frames = (int)Math.Clamp(Math.Floor(sum / _count * 60.0), MinStepFrames, MaxStepFrames);
            }
            Interlocked.Add(ref _totalFrames, frames);
            return frames;
        }

        /// <summary>
        /// A step as the game's update takes it: never shorter than <paramref name="frames"/> / 60 s (whole 100 ns ticks rounded
        /// up), so the event VM's frame delay (elapsed × 60) never falls below the whole frames and a wait never ends a frame late.
        /// </summary>
        public static TimeSpan StepTime(int frames) =>
            TimeSpan.FromTicks((frames * TimeSpan.TicksPerSecond + 59) / 60);
    }
}
