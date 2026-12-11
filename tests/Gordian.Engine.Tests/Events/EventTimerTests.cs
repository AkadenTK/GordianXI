// tests/Gordian.Engine.Tests/Events/EventTimerTests.cs
using System;
using Gordian.Engine.Events;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Events
{
    /// <summary>The event timer window (#1035): its count as the controller keeps it, and the text it shows.</summary>
    public class EventTimerTests
    {
        [Fact]
        public void Timer_CountsDownAtSixtyFramesASecond_NeverBelowZero_AndOpensOnce()
        {
            var controller = new EventDialogController();
            var host = (IEventVmHost)controller;
            Assert.Null(controller.EventTimerFrames);
            Assert.Equal(0, host.EventTimerFrames);

            host.OpenEventTimer(600); // the Rune Fencer quiz's ten seconds
            Assert.Equal(600, controller.EventTimerFrames);
            controller.Tick(TimeSpan.FromSeconds(1));
            Assert.Equal(540, host.EventTimerFrames);
            host.OpenEventTimer(60); // already open: 0xB4 sub 0x0A does nothing
            Assert.Equal(540, controller.EventTimerFrames);
            controller.Tick(TimeSpan.FromSeconds(10));
            Assert.Equal(0, controller.EventTimerFrames);

            host.CloseEventTimer();
            Assert.Null(controller.EventTimerFrames);
            Assert.Equal(0, host.EventTimerFrames);
        }

        [Theory]
        [InlineData(600, "0:09")] // retail shows 0:09 as the window opens
        [InlineData(541, "0:09")]
        [InlineData(540, "0:08")]
        [InlineData(61, "0:01")]
        [InlineData(60, "0:00")] // 0:00 for the last second
        [InlineData(1, "0:00")]
        [InlineData(0, "0:00")]
        [InlineData(3661, "1:01")]
        public void Text_ShowsTheWholeSecondsBelowTheCount(int frames, string text) =>
            Assert.Equal(text, StockUiEventTimer.Text(frames));
    }
}
