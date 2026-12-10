// src/Gordian.Core/World/SceneClock.cs
using System;
using System.Diagnostics;

namespace Gordian.Core.World
{
    /// <summary>
    /// The clock the scene's timings run on, in seconds on the wall clock's scale: the event camera and fades
    /// (<c>EventPresentation</c>), actor colour fades and actor effects (<see cref="ActorColorTrack.Now"/>), the animation's
    /// frame-time claim (<see cref="Animation.EntityAnimationState.ClaimFrameTime"/>), door leaves and the zone loading fade.
    /// It is the wall clock, unless the cutscene capture sets its stepped game clock here (<c>docs/events/capture-mode.md</c>),
    /// so all of them keep step with the event VM.
    /// </summary>
    public static class SceneClock
    {
        /// <summary>A clock that replaces the wall clock for the whole process, in seconds on its scale, or null.</summary>
        public static Func<double>? Override { get; set; }

        /// <summary>The clock now, in seconds.</summary>
        public static double Seconds => Override?.Invoke() ?? Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        /// <summary>The clock now in <see cref="Stopwatch"/> ticks (an override rounded up to a whole tick).</summary>
        public static long Timestamp => Override is { } clock ? (long)Math.Ceiling(clock() * Stopwatch.Frequency) : Stopwatch.GetTimestamp();
    }
}
