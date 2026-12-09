// tests/Gordian.Engine.Tests/Capture/CaptureGateTests.cs
using System;
using System.Collections.Generic;
using Gordian.Engine.Capture;
using Gordian.Engine.Events;
using Xunit;

namespace Gordian.Engine.Tests.Capture
{
    /// <summary>
    /// The advance gate against the cutscene capture spec's gate cases (all at 30 fps, the prompt shown at frame 0, two
    /// 60 Hz ticks a frame): the frame the gate opens, and the press 15 frames later with the default hold.
    /// </summary>
    public class CaptureGateTests
    {
        private const int TicksPerFrame = 2;

        /// <summary>Something on screen in a gate case: what holds the gate on frame <c>f</c>.</summary>
        private delegate string? Thing(int frame);

        /// <summary>A motion that does not loop, <paramref name="lengthTicks"/> long, started at <paramref name="start"/>: it holds until it ends.</summary>
        private static Thing Motion(int start, int lengthTicks) => f =>
            (f - start) * TicksPerFrame < lengthTicks ? "motion 0x010E7001 tlk0" : null;

        /// <summary>A looping motion with a <paramref name="cycleTicks"/> cycle, started at <paramref name="start"/>.</summary>
        private static Thing Loop(int start, int cycleTicks) => f =>
        {
            int elapsed = (f - start) * TicksPerFrame;
            int lastLoopEnd = elapsed / cycleTicks * cycleTicks;
            return CaptureGate.IsLoopSettled(cycleTicks, lastLoopEnd) ? null : "motion 0x010E7001 idl0";
        };

        /// <summary>An effect started at <paramref name="start"/> that never ends.</summary>
        private static Thing Effect(int start) => f =>
            CaptureGate.IsEffectSettled(false, (f - start) * TicksPerFrame) ? null : "effect 0x010E7001 bind";

        /// <summary>A camera move that ends at <paramref name="end"/>.</summary>
        private static Thing Camera(int end) => f => f < end ? "camera" : null;

        /// <summary>
        /// Runs the gate on a prompt from frame 0 with <paramref name="things"/> on screen; returns the frame it opened and
        /// the frame of the press (the frame after the one that planned it), each -1 when none came by frame 1000.
        /// </summary>
        private static (int Open, int Press, bool Forced) Run(CaptureAdvanceMode mode, int modeHold, params Thing[] things)
        {
            var gate = new CaptureGate();
            int open = -1;
            for (int f = 0; f < 1000; f++)
            {
                var holds = new List<string>();
                foreach (var thing in things)
                {
                    if (thing(f) is { } hold) holds.Add(hold);
                }
                var result = gate.Update(CaptureDialogState.Prompt, 6833, holds, mode, CaptureSettings.DefaultHoldFrames, modeHold, false);
                Assert.True(result.Checked);
                if (result.OpenedNow) open = f;
                if (result.State == CaptureGateState.Closed) Assert.NotEmpty(result.HeldBy);
                if (result.PressNext) return (open, f + 1, result.ForcedNext);
            }
            return (open, -1, false);
        }

        private static (int Open, int Press, bool Forced) Gated(params Thing[] things) => Run(CaptureAdvanceMode.Gated, 0, things);

        [Fact]
        public void NothingRunning_OpensAtOnce() => Assert.Equal((0, 15, false), Gated());

        [Fact]
        public void FortyTickMotion_OpensWhenItEnds() => Assert.Equal((20, 35, false), Gated(Motion(0, 40)));

        [Fact]
        public void ThirtyTickLoop_OpensAfterTwoSeconds_FourCycles() => Assert.Equal((60, 75, false), Gated(Loop(0, 30)));

        [Fact]
        public void FortyTwoTickLoop_OpensAfterThreeCycles() => Assert.Equal((63, 78, false), Gated(Loop(0, 42)));

        [Fact]
        public void LongLoop_OpensAfterOneCycle() => Assert.Equal((90, 105, false), Gated(Loop(0, 180)));

        [Fact]
        public void IdleStartedLongAgo_IsAlreadySettled() => Assert.Equal((0, 15, false), Gated(Loop(-300, 60)));

        [Fact]
        public void MotionAndCameraMove_OpensWhenTheLaterEnds() => Assert.Equal((35, 50, false), Gated(Motion(0, 40), Camera(35)));

        [Fact]
        public void EffectStillRunning_OpensAtTwoSeconds() => Assert.Equal((60, 75, false), Gated(Effect(0)));

        [Fact]
        public void MotionThatNeverEnds_IsForcedAtTheTimeout() => Assert.Equal((-1, 900, true), Gated(Motion(0, int.MaxValue)));

        [Fact]
        public void HoldMode_PressesNFramesAfterThePrompt_IgnoringTheGate() =>
            Assert.Equal((-1, 10, false), Run(CaptureAdvanceMode.Hold, 10, Motion(0, int.MaxValue)));

        [Fact]
        public void ManualMode_NeverPresses_ButStillOpens() => Assert.Equal((20, -1, false), Run(CaptureAdvanceMode.Manual, 0, Motion(0, 40)));

        [Fact]
        public void ForcedPress_NamesWhatNeverSettled()
        {
            var gate = new CaptureGate();
            CaptureGateFrame result = default;
            for (int f = 0; f < CaptureGate.TimeoutFrames && !result.PressNext; f++)
                result = gate.Update(CaptureDialogState.Prompt, 1, new[] { "motion 0x010E7001 tlk0" }, CaptureAdvanceMode.Gated, 15, 0, false);
            Assert.True(result.ForcedNext);
            Assert.Equal(new[] { "motion 0x010E7001 tlk0" }, result.HeldBy);
        }

        [Fact]
        public void ChoiceWithNoAnswer_WaitsAndPauses_ThenPressesOnceAnswered()
        {
            var gate = new CaptureGate();
            for (int f = 0; f < 2000; f++)
            {
                var waiting = gate.Update(CaptureDialogState.Choice, 15628, Array.Empty<string>(), CaptureAdvanceMode.Gated, 15, 0, answerQueued: false);
                Assert.Equal((CaptureGateState.Waiting, true, false), (waiting.State, waiting.Pause, waiting.PressNext));
            }
            // The answer arrives long after the hold: the next frame presses, and the wait never counted toward the timeout.
            var answered = gate.Update(CaptureDialogState.Choice, 15628, Array.Empty<string>(), CaptureAdvanceMode.Gated, 15, 0, answerQueued: true);
            Assert.Equal((CaptureGateState.Open, false, true, false), (answered.State, answered.Pause, answered.PressNext, answered.ForcedNext));
        }

        [Fact]
        public void NewPrompt_StartsTheGateOver()
        {
            var gate = new CaptureGate();
            for (int f = 0; f < 10; f++) gate.Update(CaptureDialogState.Prompt, 1, Array.Empty<string>(), CaptureAdvanceMode.Gated, 15, 0, false);
            // A different message without a frame in between: open again from its own frame 0.
            var next = gate.Update(CaptureDialogState.Prompt, 2, Array.Empty<string>(), CaptureAdvanceMode.Gated, 15, 0, false);
            Assert.True(next.OpenedNow);
            var none = gate.Update(CaptureDialogState.None, null, Array.Empty<string>(), CaptureAdvanceMode.Gated, 15, 0, false);
            Assert.False(none.Checked);
        }
    }
}
