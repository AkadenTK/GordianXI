// tests/Gordian.Core.Tests/Animation/MotionTraceTests.cs
using System.Collections.Generic;
using System.Diagnostics;
using Gordian.Core.Animation;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Tests.Shared;
using Xunit;

namespace Gordian.Core.Tests.Animation
{
    /// <summary>
    /// The motion trace the cutscene capture reads (docs/events/capture-mode.md): starts, ends and finished loops of the
    /// body's motion, with the routine's DAT name and length.
    /// </summary>
    public class MotionTraceTests
    {
        /// <summary>One presented frame at 30 fps: two 60 Hz ticks.</summary>
        private const float Frame = 2f / 60f;

        private static AnimationClip Clip(string name, float seconds) => new()
        {
            Name = name,
            KeyFrameDuration = 1f,
            NumFrames = (int)System.MathF.Round(seconds * 30f) + 1,
        };

        /// <summary>
        /// A model with a 1 s idle, a one-shot 40-tick gesture <c>kesu</c> and a talk <c>tlk0</c> whose 30-tick clip loops
        /// until replaced (op 0x05 loop count 0).
        /// </summary>
        private static EntityModel Model()
        {
            var model = new EntityModel { Name = "Test" };
            model.Animations["idl"] = Clip("idl", 1f);
            model.Animations["kn0"] = Clip("kn0", 40 / 60f);
            model.Animations["tk0"] = Clip("tk0", 30 / 60f);
            model.RawMotionRoutines["kesu"] = MotionRoutineDecoder.Decode(MotionRoutineBuilder.Routine(40,
                MotionRoutineBuilder.PlayClip("kn0?", 0, 40, 0, 0, 1)), "kesu")!;
            model.RawMotionRoutines["tlk0"] = MotionRoutineDecoder.Decode(MotionRoutineBuilder.Routine(30,
                MotionRoutineBuilder.PlayClip("tk0?", 0, 30, 0, 0, 0)), "tlk0")!;
            model.RebuildMotionRoutines();
            return model;
        }

        private static ActionRequest Gesture(string routine) => new()
        {
            Motion = ActionMotion.EventMotion,
            Routine = routine,
            ReceivedTimestamp = Stopwatch.GetTimestamp(),
        };

        [Fact]
        public void Attach_ReportsTheIdleAlreadyPlaying_WithItsCompletedLoops()
        {
            var model = Model();
            var state = new EntityAnimationState();
            for (int i = 0; i < 70; i++) state.Advance(Frame, AnimationCategory.Idle, 0, model);

            var snapshot = state.AttachTrace(_ => { });

            Assert.NotNull(snapshot);
            var idle = snapshot.Value;
            Assert.Equal(("idl0", true, 60), (idle.Routine, idle.Loops, idle.CycleTicks)); // the joined stance clip as its DAT part
            Assert.Equal(2, idle.Count); // 69 frames of 2 ticks after the first: 138 ticks, two cycles
            Assert.Equal(120, idle.LoopEndTicks);
        }

        [Fact]
        public void OneShotGesture_StartsReplacingTheIdle_AndFinishesAfterItsLength()
        {
            var model = Model();
            var state = new EntityAnimationState();
            state.Advance(Frame, AnimationCategory.Idle, 0, model);
            var traces = new List<(int Frame, MotionTrace Trace)>();
            int frame = 0;
            state.AttachTrace(t => traces.Add((frame, t)));

            state.EnqueueAction(Gesture("kesu"));
            for (frame = 0; frame < 25; frame++) state.Advance(Frame, AnimationCategory.Idle, 0, model);

            Assert.Contains(traces, t => t.Frame == 0 && t.Trace is { Kind: MotionTraceKind.Ended, Routine: "idl0", Why: MotionEndReason.Replaced });
            var started = Assert.Single(traces, t => t.Trace is { Kind: MotionTraceKind.Started, Routine: "kesu" });
            Assert.Equal((0, false, 40), (started.Frame, started.Trace.Loops, started.Trace.LengthTicks));
            // The start frame already plays two ticks of it (GordianXI advances a motion on the frame it starts), so its 40
            // ticks are over on the 20th frame it plays: frame 19.
            var ended = Assert.Single(traces, t => t.Trace is { Kind: MotionTraceKind.Ended, Routine: "kesu" });
            Assert.Equal((19, MotionEndReason.Finished), (ended.Frame, ended.Trace.Why));
            // The stance comes back on the same frame.
            Assert.Contains(traces, t => t.Frame == 19 && t.Trace is { Kind: MotionTraceKind.Started, Routine: "idl0", Loops: true });
        }

        [Fact]
        public void LoopingGesture_ReportsEachCycle_AndIsReplacedByTheNext()
        {
            var model = Model();
            var state = new EntityAnimationState();
            state.Advance(Frame, AnimationCategory.Idle, 0, model);
            var traces = new List<(int Frame, MotionTrace Trace)>();
            int frame = 0;
            state.AttachTrace(t => traces.Add((frame, t)));

            state.EnqueueAction(Gesture("tlk0"));
            for (frame = 0; frame < 46; frame++) state.Advance(Frame, AnimationCategory.Idle, 0, model);
            state.EnqueueAction(Gesture("kesu"));
            state.Advance(Frame, AnimationCategory.Idle, 0, model);

            var started = Assert.Single(traces, t => t.Trace is { Kind: MotionTraceKind.Started, Routine: "tlk0" });
            Assert.Equal((true, 30), (started.Trace.Loops, started.Trace.CycleTicks));
            var loops = traces.FindAll(t => t.Trace.Kind == MotionTraceKind.Looped && t.Trace.Routine == "tlk0");
            Assert.Equal(new[] { (14, 1, 30), (29, 2, 60), (44, 3, 90) },
                loops.ConvertAll(l => (l.Frame, l.Trace.Count, l.Trace.LoopEndTicks)).ToArray());
            Assert.Contains(traces, t => t.Trace is { Kind: MotionTraceKind.Ended, Routine: "tlk0", Why: MotionEndReason.Replaced });
            Assert.Contains(traces, t => t.Trace is { Kind: MotionTraceKind.Started, Routine: "kesu" });
        }

        [Fact]
        public void Detached_ReportsNothing()
        {
            var model = Model();
            var state = new EntityAnimationState();
            int calls = 0;
            state.AttachTrace(_ => calls++);
            state.DetachTrace();
            state.EnqueueAction(Gesture("kesu"));
            for (int i = 0; i < 30; i++) state.Advance(Frame, AnimationCategory.Idle, 0, model);
            Assert.Equal(0, calls);
        }

        [Fact]
        public void PendingEventMotion_NamesAGestureNotStartedYet()
        {
            var state = new EntityAnimationState();
            state.EnqueueAction(Gesture("tlk0"));
            Assert.Equal("tlk0", state.PendingEventMotion);
            state.Advance(Frame, AnimationCategory.Idle, 0, Model());
            Assert.Null(state.PendingEventMotion);
        }
    }
}
