// tests/Gordian.Engine.Tests/Graphics/ActionEffectSpanTests.cs
using System.Numerics;
using Gordian.Core.Resources.Graphics;
using Gordian.Engine.Graphics;
using Xunit;

namespace Gordian.Engine.Tests.Graphics
{
    /// <summary>
    /// The frame of an action effect generator that spans the two actors (#731, SourceToTargetBasis / TargetToSourceBasis):
    /// +X toward the other actor's joint reference with its particles' positions scaled by the distance to it, in the
    /// carrier's raw model space (+X ahead, Y down, +Z on the left).
    /// </summary>
    public class ActionEffectSpanTests
    {
        private static void Near(Vector3 expected, Vector3 actual)
        {
            Assert.Equal(expected.X, actual.X, 3);
            Assert.Equal(expected.Y, actual.Y, 3);
            Assert.Equal(expected.Z, actual.Z, 3);
        }

        [Theory]
        [InlineData(ParticleAttachType.SourceToTargetBasis, true)]
        [InlineData(ParticleAttachType.TargetToSourceBasis, true)]
        [InlineData(ParticleAttachType.SourceActor, false)]
        [InlineData(ParticleAttachType.TargetActor, false)]
        [InlineData(ParticleAttachType.SourceActorTargetFacing, false)]
        public void OnlyTheBasisTypes_SpanTheActors(ParticleAttachType attach, bool expected) =>
            Assert.Equal(expected, ActionEffectPlayer.SpansToTheOtherActor(new ParticleGeneratorDefinition { AttachType = attach }));

        /// <summary>Spirits Within's <c>g010</c>: source reference 1 on the actor, target reference 49 on the target.</summary>
        [Fact]
        public void TheOtherEnd_IsTheOtherActorsReference()
        {
            var onActor = new ParticleGeneratorDefinition { AttachType = ParticleAttachType.SourceToTargetBasis, AttachedJoint0 = 1, AttachedJoint1 = 49 };
            var onTarget = new ParticleGeneratorDefinition { AttachType = ParticleAttachType.TargetToSourceBasis, AttachedJoint0 = 21, AttachedJoint1 = 6 };
            Assert.Equal(49, ActionEffectPlayer.OtherJointReference(onActor));
            Assert.Equal(21, ActionEffectPlayer.OtherJointReference(onTarget));
        }

        /// <summary>
        /// The hit point references end a span at the actor's centre (retail Spirits Within on Fafnir, 2026-12-01); any other
        /// reference is its own end.
        /// </summary>
        [Theory]
        [InlineData(49, 21)]
        [InlineData(50, 21)]
        [InlineData(1, 1)]
        [InlineData(21, 21)]
        [InlineData(48, 48)]
        public void TheHitPointReferences_EndAtTheCentre(int reference, int expected) =>
            Assert.Equal(expected, ActionEffectPlayer.SpanEndReference(reference));

        /// <summary>
        /// The other actor 5 yalms straight ahead: the frame stays the carrier's, and a particle that has moved one unit along
        /// +X (Spirits Within's <c>g010</c>: 0.032 a frame for 30 frames) reaches it.
        /// </summary>
        [Fact]
        public void AnOtherActorAhead_KeepsTheFrameAndScalesToReachIt()
        {
            var (rotation, length) = ActionEffectPlayer.SpanBasis(new Vector3(5f, 0f, 0f));
            Assert.Equal(5f, length, 3);
            Assert.True(rotation.IsIdentity);
            Near(new Vector3(5f, 0f, 0f), Vector3.Transform(Vector3.UnitX * length, rotation));
        }

        [Fact]
        public void AnOtherActorOnTheLeftAndBelow_TurnsXTowardIt()
        {
            var toOther = new Vector3(0f, 1f, 3f);
            var (rotation, length) = ActionEffectPlayer.SpanBasis(toOther);
            Assert.Equal(toOther.Length(), length, 3);
            Near(toOther, Vector3.TransformNormal(Vector3.UnitX, rotation) * length);
            // Y stays as near the carrier's down as the line allows, and the frame is not mirrored.
            Assert.True(Vector3.TransformNormal(Vector3.UnitY, rotation).Y > 0.9f);
            Assert.Equal(1f, rotation.GetDeterminant(), 3);
        }

        [Fact]
        public void AnOtherActorStraightAbove_StillGivesAFrame()
        {
            var (rotation, length) = ActionEffectPlayer.SpanBasis(new Vector3(0f, -2f, 0f));
            Assert.Equal(2f, length, 3);
            Near(new Vector3(0f, -1f, 0f), Vector3.TransformNormal(Vector3.UnitX, rotation));
            Assert.Equal(1f, rotation.GetDeterminant(), 3);
        }

        [Fact]
        public void TwoReferencesOnTheSameSpot_LeaveTheGeneratorAsAuthored()
        {
            var (rotation, length) = ActionEffectPlayer.SpanBasis(Vector3.Zero);
            Assert.True(rotation.IsIdentity);
            Assert.Equal(1f, length);
        }
    }
}
