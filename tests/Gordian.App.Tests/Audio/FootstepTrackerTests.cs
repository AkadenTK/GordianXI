// tests/Gordian.App.Tests/Audio/FootstepTrackerTests.cs
using Gordian.Core.Animation;
using Gordian.Core.Resources.Models;
using Gordian.Core.World;
using Gordian.Engine.Animation;
using Xunit;

namespace Gordian.App.Tests.Audio
{
    /// <summary>Foot landing detection from the gait clip's phase (#40), the footfall hook the step sounds and footprints share.</summary>
    public class FootstepTrackerTests
    {
        [Theory]
        [InlineData(-1f, 0.1f, false)] // first frame seen
        [InlineData(0.1f, 0.3f, false)]
        [InlineData(0.4f, 0.55f, true)] // second foot
        [InlineData(0.9f, 0.05f, true)] // wrapped: first foot
        [InlineData(0.6f, 0.8f, false)]
        public void CrossedLanding_AtTheStartAndMiddleOfTheCycle(float previous, float current, bool expected) =>
            Assert.Equal(expected, FootfallDetector.CrossedLanding(previous, current));

        [Fact]
        public void Gaits()
        {
            Assert.True(FootfallDetector.IsStepping(AnimationCategory.Run));
            Assert.True(FootfallDetector.IsStepping(AnimationCategory.CombatMoveLeft));
            Assert.False(FootfallDetector.IsStepping(AnimationCategory.Idle));
            Assert.True(FootfallDetector.IsRunning(AnimationCategory.CombatRun));
            Assert.False(FootfallDetector.IsRunning(AnimationCategory.Walk));
        }

        /// <summary>#1250: a rider holding a pose (every mount but the chocobo) steps with its mount's gait.</summary>
        [Fact]
        public void ARidersFeetAreItsMounts()
        {
            var rider = new PlayerEntity(1, 1) { Mount = MountAppearance.FromWire(MountAppearance.StatusMount, 2) };
            var raptor = new EntityModel();
            raptor.Animations["run"] = new AnimationClip { Name = "run", NumFrames = 13, KeyFrameDuration = 1 / 15f };
            var footfalls = new FootfallDetector();
            int landings = 0;
            const float frame = 1 / 60f;
            rider.MountAnimation.Advance(0f, AnimationCategory.Run, 0, raptor);
            float cycle = rider.MountAnimation.CurrentClip!.DurationSeconds;
            for (float t = 0f; t < 3f * cycle; t += frame)
            {
                rider.MountAnimation.Advance(frame, AnimationCategory.Run, 0, raptor);
                if (footfalls.Step(rider)) landings++;
            }

            Assert.InRange(landings, 5, 6); // two feet a cycle; the first frame never lands

            rider.Mount = MountAppearance.None; // on foot, its own animation counts, and it stands
            rider.MountAnimation.Advance(cycle / 2, AnimationCategory.Run, 0, raptor);
            Assert.False(footfalls.Step(rider));
        }
    }
}
