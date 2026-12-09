// tests/Gordian.Engine.Tests/Capture/CaptureCommandsTests.cs
using System;
using System.Globalization;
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

        [Theory]
        [InlineData("disarm", true, "Capture: disarmed.", false)]
        [InlineData("arm", false, "Capture: armed.", true)]
        public void ArmAndDisarm_SetArmed(string args, bool before, string reply, bool after)
        {
            var settings = new CaptureSettings { Armed = before };
            Assert.Equal(reply, Run(settings, args));
            Assert.Equal(after, settings.Armed);
        }

        /// <summary>Each setter's reply and the setting it changes, read back as invariant text.</summary>
        [Theory]
        [InlineData("hold 30", "Capture: gate hold 30 frames.", nameof(CaptureSettings.HoldFrames), "30")]
        [InlineData("choices 2,1", "Capture: choices 2,1.", nameof(CaptureSettings.ChoicesText), "2,1")]
        [InlineData("stamp off", "Capture: stamp off.", nameof(CaptureSettings.Stamp), "False")]
        [InlineData("lossless on", "Capture: video lossless (FFV1) from the next run.", nameof(CaptureSettings.Lossless), "True")]
        [InlineData("pre 3.5", "Capture: pre 3.5 s.", nameof(CaptureSettings.PreSeconds), "3.5")]
        [InlineData("post 1", "Capture: post 1 s.", nameof(CaptureSettings.PostSeconds), "1")]
        [InlineData("grace 12", "Capture: grace 12 s.", nameof(CaptureSettings.GraceSeconds), "12")]
        public void Setters_ReplyAndChangeTheirSetting(string args, string reply, string setting, string value)
        {
            var settings = new CaptureSettings();
            Assert.NotEqual(value, Read(settings, setting)); // the default differs, so the change is seen
            Assert.Equal(reply, Run(settings, args));
            Assert.Equal(value, Read(settings, setting));
        }

        private static string Read(CaptureSettings settings, string property) =>
            Convert.ToString(typeof(CaptureSettings).GetProperty(property)!.GetValue(settings), CultureInfo.InvariantCulture)!;

        [Fact]
        public void Video_IsNearLosslessByDefault() => Assert.False(new CaptureSettings().Lossless);

        [Fact]
        public void Mode_SetsHoldManualAndGated_InAnyCase()
        {
            var settings = new CaptureSettings();
            Assert.Equal("Capture: mode hold 20.", Run(settings, "mode hold 20"));
            Assert.Equal((CaptureAdvanceMode.Hold, 20), (settings.Mode, settings.ModeHoldFrames));
            Assert.Equal("Capture: mode manual.", Run(settings, "mode manual"));
            Assert.Equal(CaptureAdvanceMode.Manual, settings.Mode);
            Assert.Equal("Capture: mode gated.", Run(settings, "Mode Gated"));
            Assert.Equal(CaptureAdvanceMode.Gated, settings.Mode);
        }

        [Fact]
        public void Choose_AddsAnAnswerAfterTheQueuedOnes_TakenInOrder()
        {
            var settings = new CaptureSettings();
            Run(settings, "choices 2,1");
            Assert.Equal("Capture: choice 3 queued.", Run(settings, "choose 3"));
            Assert.Equal("2,1,3", settings.ChoicesText);
            Assert.Equal(2, settings.TakeChoice());
            Assert.Equal("1,3", settings.ChoicesText);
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
