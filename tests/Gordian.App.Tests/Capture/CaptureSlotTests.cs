// tests/Gordian.App.Tests/Capture/CaptureSlotTests.cs
using Gordian.App.Capture;
using Xunit;

namespace Gordian.App.Tests.Capture
{
    /// <summary>The capture's frame slots: 1/30 s apart on a fixed schedule, started again when a frame misses a whole slot.</summary>
    public class CaptureSlotTests
    {
        private const long Frequency = 3_000_000; // 100,000 ticks a slot

        [Fact]
        public void FirstFrame_StartsTheSchedule_Now()
        {
            long start = 0, slots = 0;
            Assert.Equal(500, CaptureDriver.NextSlot(500, ref start, ref slots, Frequency));
            Assert.Equal((500L, 0L), (start, slots));
        }

        [Theory]
        [InlineData(150_000, 200_000)] // early: waits for its slot
        [InlineData(250_000, 200_000)] // late by half a slot: the slot stands, the frame does not wait
        [InlineData(300_000, 200_000)] // late by exactly a slot: still on the schedule
        public void Frame_KeepsToTheSchedule(long now, long expected)
        {
            long start = 100_000, slots = 1; // slot 1 at 200,000
            Assert.Equal(expected, CaptureDriver.NextSlot(now, ref start, ref slots, Frequency));
            Assert.Equal((100_000L, 1L), (start, slots));
        }

        [Fact]
        public void FrameMissingAWholeSlot_StartsTheScheduleAgain()
        {
            long start = 100_000, slots = 1; // slot 1 at 200,000
            Assert.Equal(300_001, CaptureDriver.NextSlot(300_001, ref start, ref slots, Frequency));
            Assert.Equal((300_001L, 0L), (start, slots));
        }
    }
}
