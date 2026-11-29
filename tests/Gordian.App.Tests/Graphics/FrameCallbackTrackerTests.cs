// tests/Gordian.App.Tests/Graphics/FrameCallbackTrackerTests.cs
using System;
using System.Diagnostics;
using Gordian.App.Graphics;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>Whether the Wayland compositor is drawing the viewport, from its frame callbacks (#694).</summary>
    public class FrameCallbackTrackerTests
    {
        private static long Ms(double ms) => (long)(ms / 1000.0 * Stopwatch.Frequency);

        private static readonly double TimeoutMs = FrameCallbackTracker.Timeout.TotalMilliseconds;

        [Fact]
        public void Shown_BeforeTheFirstRequest()
        {
            var tracker = new FrameCallbackTracker();
            Assert.True(tracker.NeedsRequest);
            Assert.True(tracker.IsShown(Ms(10_000)));
        }

        [Fact]
        public void AnsweredInTime_StaysShown_AndAsksAgain()
        {
            var tracker = new FrameCallbackTracker();
            tracker.Requested(Ms(1000));
            Assert.False(tracker.NeedsRequest);
            Assert.True(tracker.IsShown(Ms(1010)));

            tracker.Answered();

            Assert.True(tracker.NeedsRequest);
            Assert.True(tracker.IsShown(Ms(1016 + 10 * TimeoutMs)));
        }

        [Fact]
        public void UnansweredPastTheTimeout_IsNotShown()
        {
            var tracker = new FrameCallbackTracker();
            tracker.Requested(Ms(1000));
            Assert.True(tracker.IsShown(Ms(1000 + TimeoutMs)));
            Assert.False(tracker.IsShown(Ms(1000 + TimeoutMs + 1)));
            Assert.False(tracker.NeedsRequest); // one callback outstanding at a time
        }

        [Fact]
        public void AnswerSeenOverdue_StaysHidden_UntilACallbackIsAnsweredInTime()
        {
            // Restored after a minimise, or a compositor that answers hidden surfaces about once a second.
            var tracker = new FrameCallbackTracker();
            tracker.Requested(Ms(1000));
            Assert.False(tracker.IsShown(Ms(1300)));
            tracker.Answered();
            Assert.False(tracker.IsShown(Ms(2000)));
            Assert.True(tracker.NeedsRequest);

            tracker.Requested(Ms(2000));
            Assert.False(tracker.IsShown(Ms(2010)));
            tracker.Answered();

            Assert.True(tracker.IsShown(Ms(2033)));
        }

        [Fact]
        public void AnswerDispatchedAfterARenderThreadStall_CountsAsInTime()
        {
            // The answer came while the render thread spent 600 ms on a zone; it is dispatched before the next check.
            var tracker = new FrameCallbackTracker();
            tracker.Requested(Ms(1000));
            Assert.True(tracker.IsShown(Ms(1005)));

            tracker.Answered();

            Assert.True(tracker.IsShown(Ms(1600)));
        }

        [Fact]
        public void Doubt_LastsUntilACallbackRequestedAfterItIsAnsweredInTime()
        {
            // The window lost the focus while a callback was outstanding: that callback's answer proves nothing.
            var tracker = new FrameCallbackTracker();
            Assert.False(tracker.IsDoubted);
            tracker.Requested(Ms(1000));

            tracker.Doubt();
            Assert.True(tracker.IsDoubted);
            tracker.Answered();
            Assert.True(tracker.IsDoubted);

            tracker.Requested(Ms(1033));
            Assert.True(tracker.IsShown(Ms(1040)));
            tracker.Answered();

            Assert.False(tracker.IsDoubted);
        }

        [Fact]
        public void Doubt_StaysWhileTheCallbackAfterItGoesUnanswered()
        {
            // Minimised: the focus goes first, then the callbacks stop.
            var tracker = new FrameCallbackTracker();
            tracker.Doubt();
            tracker.Requested(Ms(1000));
            Assert.False(tracker.IsShown(Ms(1000 + TimeoutMs + 1)));

            tracker.Answered(); // restored: late, so neither shown nor proven
            Assert.True(tracker.IsDoubted);
            Assert.False(tracker.IsShown(Ms(5000)));

            tracker.Requested(Ms(5000));
            tracker.Answered();
            Assert.False(tracker.IsDoubted);
            Assert.True(tracker.IsShown(Ms(5016)));
        }

        [Fact]
        public void Reset_ForgetsTheOutstandingCallback_AndCountsAsShown()
        {
            var tracker = new FrameCallbackTracker();
            tracker.Requested(Ms(1000));
            Assert.False(tracker.IsShown(Ms(5000)));

            tracker.Reset();

            Assert.True(tracker.NeedsRequest);
            Assert.True(tracker.IsShown(Ms(5000)));
            // An answer with nothing outstanding changes nothing.
            tracker.Answered();
            Assert.True(tracker.IsShown(Ms(9000)));
        }
    }
}
