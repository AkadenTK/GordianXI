// tests/Gordian.Engine.Tests/Graphics/ActionEffectFacingTests.cs
using System.Numerics;
using Gordian.Core.Resources.Graphics;
using Gordian.Engine.Graphics;
using Xunit;

namespace Gordian.Engine.Tests.Graphics
{
    /// <summary>
    /// The frame of a target-facing action effect generator (#718): +Z toward the other actor, +X on the carrier's right,
    /// in the carrier's raw model space (+X ahead, +Z on the left), as the spikes' rings stand in retail.
    /// </summary>
    public class ActionEffectFacingTests
    {
        private static void Near(Vector3 expected, Vector3 actual)
        {
            Assert.Equal(expected.X, actual.X, 3);
            Assert.Equal(expected.Y, actual.Y, 3);
            Assert.Equal(expected.Z, actual.Z, 3);
        }

        [Theory]
        [InlineData(ParticleAttachType.SourceActorTargetFacing, true)]
        [InlineData(ParticleAttachType.TargetActorSourceFacing, false)]
        [InlineData(ParticleAttachType.SourceActor, false)]
        [InlineData(ParticleAttachType.TargetActor, false)]
        public void OnlyTheSourceSideTargetFacingType_FacesTheOtherActor(ParticleAttachType attach, bool expected) =>
            Assert.Equal(expected, ActionEffectPlayer.FacesTheOtherActor(new ParticleGeneratorDefinition { AttachType = attach }));

        /// <summary>
        /// The other actor straight ahead (Fafnir in front of the spiked Hume): the generator's +X lies on the carrier's right
        /// (-Z), its +Z ahead, so the ring (turned to face +X, placed 0.3 along -X) stands side-on, 0.3 to the left.
        /// </summary>
        [Fact]
        public void AnOtherActorAhead_PutsTheGeneratorsXOnTheCarriersRight()
        {
            var basis = ActionEffectPlayer.FacingBasis(new Vector3(6f, -1f, 0f));
            Near(new Vector3(0, 0, -1), Vector3.TransformNormal(Vector3.UnitX, basis));
            Near(new Vector3(1, 0, 0), Vector3.TransformNormal(Vector3.UnitZ, basis));
            Near(Vector3.UnitY, Vector3.TransformNormal(Vector3.UnitY, basis));
            Near(new Vector3(0, 0, 0.3f), Vector3.Transform(new Vector3(-0.3f, 0, 0), basis));
        }

        [Fact]
        public void AnOtherActorOnTheLeft_TurnsTheFrameToFaceIt()
        {
            var basis = ActionEffectPlayer.FacingBasis(new Vector3(0f, 0f, 4f));
            Near(new Vector3(0, 0, 1), Vector3.TransformNormal(Vector3.UnitZ, basis));
            Near(new Vector3(1, 0, 0), Vector3.TransformNormal(Vector3.UnitX, basis));
        }

        [Fact]
        public void AnOtherActorOnTheCarrier_FacesAhead()
        {
            var basis = ActionEffectPlayer.FacingBasis(new Vector3(0f, -2f, 0f));
            Near(new Vector3(1, 0, 0), Vector3.TransformNormal(Vector3.UnitZ, basis));
            Assert.Equal(1f, basis.GetDeterminant(), 3);
        }

        [Theory]
        [InlineData(ParticleAttachType.TargetActorSourceFacing, true)]
        [InlineData(ParticleAttachType.SourceActorTargetFacing, false)]
        [InlineData(ParticleAttachType.TargetActor, false)]
        [InlineData(ParticleAttachType.TargetToSourceBasis, false)]
        public void OnlyTheTargetSideSourceFacingType_FacesAlongTheAction(ParticleAttachType attach, bool expected) =>
            Assert.Equal(expected, ActionEffectPlayer.FacesAlongTheAction(new ParticleGeneratorDefinition { AttachType = attach }));

        /// <summary>
        /// A target facing its attacker (the rig's goblin before a Hume, #731): the frame turns half round, so Spirits
        /// Within's crescent, based 0.9 along -X, lands toward the attacker instead of behind the target.
        /// </summary>
        [Fact]
        public void ASourceAhead_TurnsTheFrameHalfRound()
        {
            var basis = ActionEffectPlayer.AlongTheActionBasis(new Vector3(2f, -1f, 0f));
            Near(new Vector3(-1, 0, 0), Vector3.TransformNormal(Vector3.UnitX, basis));
            Near(Vector3.UnitY, Vector3.TransformNormal(Vector3.UnitY, basis));
            Near(new Vector3(0, 0, -1), Vector3.TransformNormal(Vector3.UnitZ, basis));
            Near(new Vector3(0.9f, 0, 0), Vector3.Transform(new Vector3(-0.9f, 0, 0), basis));
            Assert.Equal(1f, basis.GetDeterminant(), 3);
        }

        [Fact]
        public void ASourceOnTheLeft_PointsXToTheRight()
        {
            var basis = ActionEffectPlayer.AlongTheActionBasis(new Vector3(0f, 0f, 3f));
            Near(new Vector3(0, 0, -1), Vector3.TransformNormal(Vector3.UnitX, basis));
            Near(new Vector3(1, 0, 0), Vector3.TransformNormal(Vector3.UnitZ, basis));
            Assert.Equal(1f, basis.GetDeterminant(), 3);
        }

        [Fact]
        public void ASourceBehind_KeepsTheCarriersHeading() =>
            Assert.True(ActionEffectPlayer.AlongTheActionBasis(new Vector3(-4f, 0f, 0f)).IsIdentity);

        [Fact]
        public void ASourceOnTheCarrier_KeepsTheCarriersHeading() =>
            Assert.True(ActionEffectPlayer.AlongTheActionBasis(new Vector3(0f, -2f, 0f)).IsIdentity);
    }
}
