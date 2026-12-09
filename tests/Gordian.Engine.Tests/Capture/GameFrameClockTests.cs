// tests/Gordian.Engine.Tests/Capture/GameFrameClockTests.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Gordian.Engine.Capture;
using Xunit;

namespace Gordian.Engine.Tests.Capture
{
    /// <summary>
    /// The capture's game clock, stepped as retail was measured to (cutscene capture spec, "Frame rate"): the mean of the four
    /// previous frame durations times 60, truncated, at least 2, nothing carried.
    /// </summary>
    public class GameFrameClockTests
    {
        /// <summary>
        /// Presents frames of the given durations (ms) and returns each frame's step, taken before it as the driver takes it:
        /// step at the frame's start, then the frame ends (its present).
        /// </summary>
        private static List<int> Steps(params double[] durationsMs)
        {
            var clock = new GameFrameClock(0);
            long t = Stopwatch.Frequency; // any start
            clock.NoteFrameEnd(t);
            var steps = new List<int>();
            foreach (double ms in durationsMs)
            {
                steps.Add(clock.Step());
                t += (long)Math.Round(ms / 1000.0 * Stopwatch.Frequency);
                clock.NoteFrameEnd(t);
            }
            return steps;
        }

        private static double[] Repeat(double ms, int count) => Array.ConvertAll(new double[count], _ => ms);

        [Fact]
        public void OnTimeFrames_StepTwo()
        {
            Assert.All(Steps(Repeat(1000.0 / 30, 100)), step => Assert.Equal(2, step));
            // Retail's overshoot (34.0 ms frames, 29.4 fps): still 2, and nothing carried, so the game falls behind real time.
            Assert.All(Steps(Repeat(34.0, 100)), step => Assert.Equal(2, step));
        }

        [Fact]
        public void A200MsHitch_GivesFourStepsOfFour_ThenTwo()
        {
            var durations = new List<double>(Repeat(33.4, 10)) { 200.0 };
            durations.AddRange(Repeat(33.4, 8));
            var steps = Steps(durations.ToArray());
            // The frame that took 200 ms is still stepped 2 (its own duration is not in the mean); the next four average
            // (3 x 33.4 + 200) / 4 = 75.05 ms = 4.5 frames: 4 each; then the hitch leaves the window.
            Assert.Equal(new[] { 2, 4, 4, 4, 4, 2, 2, 2, 2 }, steps.GetRange(10, 9).ToArray());
        }

        [Fact]
        public void TheStepIsTruncated_AndNeverBelowTwo()
        {
            Assert.Equal(new[] { 2, 2, 2, 2, 2 }, Steps(5, 5, 5, 5, 5).ToArray()); // fast frames: at least 2
            // 49.9 ms frames: 2.994 frames, truncated to 2; 50.0 ms: exactly 3.
            Assert.Equal(new[] { 2, 2, 2, 2 }, Steps(49.9, 49.9, 49.9, 49.9, 49.9).GetRange(1, 4).ToArray());
            Assert.Equal(new[] { 3, 3, 3, 3 }, Steps(50.0, 50.0, 50.0, 50.0, 50.0).GetRange(1, 4).ToArray());
        }

        [Fact]
        public void AtTheStart_FewerDurationsAreAveraged_NoneGivesTwo()
        {
            var clock = new GameFrameClock(10.0);
            Assert.Equal(2, clock.Step()); // nothing presented yet
            clock.NoteFrameEnd(Stopwatch.Frequency);
            clock.NoteFrameEnd(Stopwatch.Frequency + Stopwatch.Frequency / 10); // one 100 ms frame
            Assert.Equal(6, clock.Step());
            Assert.Equal(8, clock.TotalFrames);
            Assert.Equal(10.0 + 8 / 60.0, clock.Seconds, 9);
        }

        [Fact]
        public void StepTime_NeverGivesTheEventVmLessThanTheWholeFrames()
        {
            for (int frames = 2; frames <= 600; frames++)
            {
                double vmDelay = GameFrameClock.StepTime(frames).TotalSeconds * 60.0;
                Assert.True(vmDelay >= frames - 1e-9 && vmDelay < frames + 0.0001, $"{frames}: {vmDelay}");
            }
        }

        [Fact]
        public void TwentySecondFrames_StepTheCap()
        {
            // 20 s frames would be 1,200 frames a step: capped at 600 (10 s). The first step has no duration to average: 2.
            var steps = Steps(20_000, 20_000, 20_000, 20_000, 20_000);
            Assert.Equal(new[] { 2, 600, 600, 600, 600 }, steps.ToArray());
            Assert.Equal(600, GameFrameClock.MaxStepFrames);
        }
    }
}
