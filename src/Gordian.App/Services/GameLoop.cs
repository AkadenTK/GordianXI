// src/Gordian.App/Services/GameLoop.cs
using System;
using System.Diagnostics;
using System.Threading;
using Avalonia.Threading;
using Gordian.Core.Diagnostics;
using Gordian.Core.World;
using Gordian.Engine.Timing;

namespace Gordian.App.Services
{
    /// <summary>
    /// The game's update at retail's 30 a second (#964, <c>docs/events/vm.md</c>, "The game clock"). A thread of its own waits
    /// for each 1/30 s slot (<see cref="FrameSlotSchedule"/>) and runs one game step on the UI thread, where the input loop's
    /// 16 ms tick runs too, so the two never overlap. The step advances the process's <see cref="Clock"/> by whole 60 Hz frames
    /// as retail does (<see cref="GameFrameClock"/>: from the last four update intervals, nothing carried) and runs every
    /// session's event VM by it. The scene (event camera, fades, doors, actor effects, the animation's frame claim) reads the
    /// same clock through <see cref="SceneClock"/>, carried on between steps so a faster display still moves smoothly.
    /// Movement, the player's camera and input stay on the 16 ms tick. In capture mode the capturing viewport steps the
    /// clock once per presented frame instead (<c>docs/events/capture-mode.md</c>), and this loop leaves it alone meanwhile.
    /// </summary>
    internal static class GameLoop
    {
        /// <summary>The game clock, one for the process (every character's scene runs on it).</summary>
        public static GameFrameClock Clock { get; } = new(Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);

        private static readonly object Gate = new();
        private static CancellationTokenSource? _stop;
        private static Action<TimeSpan>? _step;

        /// <summary>
        /// Starts the loop (UI thread, once the main window is up): <paramref name="step"/> runs on the UI thread at every slot
        /// with the step's time (<see cref="GameFrameClock.StepTime"/>). Outside capture mode the scene clock becomes the game
        /// clock, carried on between steps (<see cref="GameFrameClock.SecondsAt"/>); capture mode sets its own reading.
        /// </summary>
        public static void Start(Action<TimeSpan> step)
        {
            ArgumentNullException.ThrowIfNull(step);
            lock (Gate)
            {
                if (_stop != null) return;
                _step = step;
                if (Capture.CaptureDriver.Current == null) SceneClock.Override = () => Clock.SecondsAt(Stopwatch.GetTimestamp());
                var stop = new CancellationTokenSource();
                _stop = stop;
                new Thread(() => Run(stop.Token)) { IsBackground = true, Name = "GordianXI Game Loop" }.Start();
            }
        }

        /// <summary>Stops the loop (the main window is closing). A step already under way finishes; no other starts.</summary>
        public static void Stop()
        {
            lock (Gate)
            {
                _stop?.Cancel();
                _stop = null;
                _step = null;
            }
        }

        private static void Run(CancellationToken token)
        {
            var schedule = new FrameSlotSchedule();
            while (!token.IsCancellationRequested)
            {
                long slot = schedule.Wait(token, spin: false);
                if (token.IsCancellationRequested) break;
                try
                {
                    // Waited for, so a slow update delays the next slot instead of queueing steps behind it: the late step
                    // then measures the long interval and steps more, as retail's does.
                    Dispatcher.UIThread.InvokeAsync(() => RunStep(slot), DispatcherPriority.Send).GetTask().Wait(token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (AggregateException ex)
                {
                    GordianLog.Error(LogCategories.App, "Game loop: the game step failed.", ex.InnerException ?? ex);
                }
            }
        }

        /// <summary>
        /// One game step (UI thread) for the slot due at <paramref name="slot"/>: the clock steps by the update interval it
        /// measures now, its reading carrying on from the slot (<see cref="GameFrameClock.Advance"/>), then the sessions step.
        /// </summary>
        private static void RunStep(long slot)
        {
            var step = _step;
            if (step == null) return;
            // The capturing viewport steps the clock and the game itself, once per presented frame.
            if (Capture.CaptureDriver.Current is { DrivesTicks: true }) return;
            int frames = Clock.Advance(Stopwatch.GetTimestamp(), slot);
            step(GameFrameClock.StepTime(frames));
        }
    }
}
