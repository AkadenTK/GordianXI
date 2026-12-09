// src/Gordian.Engine/Capture/GameFrameClock.cs
using System;
using System.Threading;

namespace Gordian.Engine.Capture
{
    /// <summary>
    /// The capture mode's game clock (<c>docs/events/capture-mode.md</c>): each presented frame's real interval becomes a
    /// whole number of 60 Hz frames, the remainder carried to the next frame, and the game (event VM, animation, event
    /// camera, fades, actor effects) advances by exactly that. An on-time frame at 30 fps steps 2, a late one 3 or more;
    /// no frame steps 1 or a fraction. Present times stay real; this clock is what the game counted.
    /// </summary>
    public sealed class GameFrameClock
    {
        /// <summary>The 60 Hz frames a presented frame steps at least (30 fps: one game update per two 60 Hz frames).</summary>
        public const int MinStepFrames = 2;

        /// <summary>
        /// The most one frame steps (ten seconds). The clock follows real time through any ordinary stall (a zone load), so
        /// the clocks that still read the wall clock stay within a 60 Hz frame of it; only a longer stall drops the rest.
        /// </summary>
        public const int MaxStepFrames = 600;

        private double _carrySeconds;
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

        /// <summary>The clock now in <see cref="System.Diagnostics.Stopwatch"/> ticks (rounded up to a whole tick).</summary>
        public long Timestamp => (long)Math.Ceiling(Seconds * System.Diagnostics.Stopwatch.Frequency);

        /// <summary>
        /// Steps the clock for a frame that took <paramref name="elapsedSeconds"/> of real time and returns the 60 Hz frames it
        /// advanced: floor((elapsed + carry) * 60), at least <see cref="MinStepFrames"/>, at most <see cref="MaxStepFrames"/>.
        /// </summary>
        public int Step(double elapsedSeconds)
        {
            double available = Math.Max(0.0, elapsedSeconds) + _carrySeconds;
            int frames = (int)Math.Floor(available * 60.0 + 1e-9);
            frames = Math.Clamp(frames, MinStepFrames, MaxStepFrames);
            _carrySeconds = Math.Clamp(available - frames / 60.0, 0.0, 1.0 / 60.0);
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
