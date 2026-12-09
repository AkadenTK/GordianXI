// tests/Gordian.App.Tests/Graphics/SceneClockTests.cs
using System.Diagnostics;
using Gordian.App.Graphics;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// The viewport's scene clock (door leaves, the zone loading fade): the wall clock, or the cutscene capture's stepped game
    /// clock while capture mode sets it, so those advance with the event VM and the event camera rather than real time.
    /// </summary>
    public class SceneClockTests
    {
        [Fact]
        public void FollowsTheOverride_ElseTheWallClock()
        {
            var previous = SceneClock.Override;
            try
            {
                double game = 1000.0;
                SceneClock.Override = () => game;
                Assert.Equal(1000.0, SceneClock.Seconds);
                game += 4 / 60.0; // a step of 4 60 Hz frames, whatever the wall clock did meanwhile
                Assert.Equal(1000.0 + 4 / 60.0, SceneClock.Seconds);

                SceneClock.Override = null;
                double wall = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
                Assert.InRange(SceneClock.Seconds, wall, wall + 1.0);
            }
            finally
            {
                SceneClock.Override = previous;
            }
        }
    }
}
