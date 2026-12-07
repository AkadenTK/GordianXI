// tests/Gordian.App.Tests/Audio/TargetCueTests.cs
using Gordian.App.Audio;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Audio
{
    /// <summary>The target change sound (#705): retail plays se10 for the first target and each one after it.</summary>
    public class TargetCueTests
    {
        [Theory]
        [InlineData(0u, 0x30u)]     // the first target
        [InlineData(0x30u, 0x31u)]  // the next one
        public void ANewTarget_PlaysTargetSwitch(uint previous, uint next) =>
            Assert.Equal(StockUiSoundCue.TargetSwitch, GameAudioService.TargetCue(previous, next));

        [Theory]
        [InlineData(0x30u, 0u)]     // cleared
        [InlineData(0x30u, 0x30u)]  // the same target again
        [InlineData(0u, 0u)]
        public void ClearingOrKeepingTheTarget_PlaysNothing(uint previous, uint next) =>
            Assert.Null(GameAudioService.TargetCue(previous, next));
    }
}
