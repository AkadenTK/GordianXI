// src/Gordian.App/Graphics/SceneClock.cs
using System;
using System.Diagnostics;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// The clock the viewport's scene timings read, in seconds on the wall clock's scale: the door leaves an event or the
    /// server opens and closes, and the zone loading screen's fade. The wall clock, unless the cutscene capture sets its game
    /// clock here (<c>docs/events/capture-mode.md</c>), so those keep step with the event VM, the event camera and fades
    /// (<c>EventPresentation.Clock</c>) and the actor effects (<c>ActorColorTrack.ClockOverride</c>).
    /// </summary>
    internal static class SceneClock
    {
        /// <summary>A clock that replaces the wall clock, or null.</summary>
        public static Func<double>? Override { get; set; }

        /// <summary>The clock now.</summary>
        public static double Seconds => Override?.Invoke() ?? Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    }
}
