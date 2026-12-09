// tests/Gordian.Engine.Tests/Capture/GameFrameClockTests.cs
using System;
using Gordian.Engine.Capture;
using Xunit;

namespace Gordian.Engine.Tests.Capture
{
    /// <summary>The capture's game clock: whole 60 Hz frames per presented frame, the remainder carried.</summary>
    public class GameFrameClockTests
    {
        [Fact]
        public void OnTimeFrames_StepTwo_EvenWithJitter()
        {
            var clock = new GameFrameClock(100.0);
            // Intervals around 1/30 s, alternating early and late, averaging exactly 1/30 s.
            double[] intervals = { 1 / 30.0 + 0.0004, 1 / 30.0 - 0.0004, 1 / 30.0 + 0.0002, 1 / 30.0 - 0.0002 };
            for (int i = 0; i < 400; i++) Assert.Equal(2, clock.Step(intervals[i % intervals.Length]));
            Assert.Equal(800, clock.TotalFrames);
            Assert.Equal(100.0 + 800 / 60.0, clock.Seconds, 9);
        }

        [Fact]
        public void LateFrame_StepsMore_AndTheRemainderCarries()
        {
            var clock = new GameFrameClock(0);
            Assert.Equal(3, clock.Step(0.055)); // 3.3 frames: 3, 0.3 carried
            Assert.Equal(2, clock.Step(1 / 30.0)); // 2.3: 2, 0.3 carried
            Assert.Equal(2, clock.Step(0.04)); // 2.7: 2, 0.7 carried
            Assert.Equal(3, clock.Step(0.04)); // 3.1: 3
            Assert.Equal(2, clock.Step(1 / 30.0)); // 2.1: 2
        }

        [Fact]
        public void EarlyFrame_NeverStepsLessThanTwo()
        {
            var clock = new GameFrameClock(0);
            Assert.Equal(2, clock.Step(0.001));
            Assert.Equal(2, clock.Step(0));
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
    }
}
