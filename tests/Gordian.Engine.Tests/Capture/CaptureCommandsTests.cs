// tests/Gordian.Engine.Tests/Capture/CaptureCommandsTests.cs
using Gordian.Engine.Capture;
using Xunit;

namespace Gordian.Engine.Tests.Capture
{
    /// <summary><c>/capture</c>: the capture mode's runtime controls.</summary>
    public class CaptureCommandsTests
    {
        private static string Run(CaptureSettings settings, string args) => CaptureCommands.Apply(settings, args, () => "STATUS");

        [Theory]
        [InlineData("")]
        [InlineData("status")]
        [InlineData("STATUS")]
        public void NoArguments_OrStatus_GivesTheStatus(string args) => Assert.Equal("STATUS", Run(new CaptureSettings(), args));

        [Fact]
        public void Commands_ChangeTheSettings()
        {
            var settings = new CaptureSettings();
            Assert.Equal("Capture: disarmed.", Run(settings, "disarm"));
            Assert.False(settings.Armed);
            Run(settings, "arm");
            Assert.True(settings.Armed);
            Assert.Equal("Capture: mode hold 20.", Run(settings, "mode hold 20"));
            Assert.Equal((CaptureAdvanceMode.Hold, 20), (settings.Mode, settings.ModeHoldFrames));
            Run(settings, "mode manual");
            Assert.Equal(CaptureAdvanceMode.Manual, settings.Mode);
            Run(settings, "Mode Gated");
            Assert.Equal(CaptureAdvanceMode.Gated, settings.Mode);
            Run(settings, "hold 30");
            Assert.Equal(30, settings.HoldFrames);
            Assert.Equal("Capture: choices 2,1.", Run(settings, "choices 2,1"));
            Run(settings, "choose 3");
            Assert.Equal("2,1,3", settings.ChoicesText);
            Assert.Equal(2, settings.TakeChoice());
            Run(settings, "stamp off");
            Assert.False(settings.Stamp);
            Assert.False(settings.Lossless); // near-lossless by default
            Assert.Equal("Capture: video lossless (FFV1) from the next run.", Run(settings, "lossless on"));
            Assert.True(settings.Lossless);
            Run(settings, "pre 3.5");
            Run(settings, "post 1");
            Run(settings, "grace 12");
            Assert.Equal((3.5, 1.0, 12.0), (settings.PreSeconds, settings.PostSeconds, settings.GraceSeconds));
        }

        [Theory]
        [InlineData("mode fast")]
        [InlineData("hold -1")]
        [InlineData("choices 2,x")]
        [InlineData("choices 0")]
        [InlineData("choose")]
        [InlineData("stamp maybe")]
        [InlineData("pre -2")]
        [InlineData("arm now")]
        [InlineData("lossless")]
        public void BadArguments_GiveTheUsage_AndChangeNothing(string args)
        {
            var settings = new CaptureSettings();
            Assert.Equal(CaptureCommands.Usage, Run(settings, args));
            Assert.Equal((CaptureAdvanceMode.Gated, 15, true, true, 2.0), (settings.Mode, settings.HoldFrames, settings.Armed, settings.Stamp, settings.PreSeconds));
            Assert.False(settings.HasChoice);
        }
    }
}
