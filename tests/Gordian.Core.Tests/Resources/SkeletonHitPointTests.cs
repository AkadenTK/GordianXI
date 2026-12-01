// tests/Gordian.Core.Tests/Resources/SkeletonHitPointTests.cs
using System.Collections.Generic;
using System.Numerics;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Xunit;

namespace Gordian.Core.Tests.Resources
{
    /// <summary>
    /// The hit point, skeleton references 49 (#699) and 50 (#718): empty in the data, placed at run time on the body's
    /// edge toward the other actor, at the lower of the two bodies' centres (reference 21).
    /// </summary>
    public class SkeletonHitPointTests
    {
        /// <summary>A Hume-like skeleton: one joint, centre 1.24 up, body edge 0.4 in front.</summary>
        private static Skeleton Body(float centre = 1.24f, float reach = 0.4f)
        {
            var references = new List<JointReference>();
            for (int i = 0; i < 128; i++) references.Add(new JointReference(0, Vector3.Zero));
            references[Skeleton.CentreReferenceIndex] = new JointReference(0, new Vector3(0, -centre, 0));
            references[Skeleton.BodyReferenceIndex] = new JointReference(0, new Vector3(0, 0, -reach));
            return new Skeleton(new List<SkeletonJoint> { new SkeletonJoint(-1, Quaternion.Identity, Vector3.Zero) }, references);
        }

        private static Vector3 Resolve(Skeleton skeleton, Vector3 other, float? otherCentre) =>
            Skeleton.ResolveHitPoint(skeleton, new[] { Vector3.Zero }, new[] { Quaternion.Identity }, new[] { Vector3.One }, other, otherCentre);

        private static void Near(Vector3 expected, Vector3 actual)
        {
            Assert.Equal(expected.X, actual.X, 3);
            Assert.Equal(expected.Y, actual.Y, 3);
            Assert.Equal(expected.Z, actual.Z, 3);
        }

        [Fact]
        public void ATallAttacker_HitsAtTheTargetsCentre_OnItsEdgeTowardTheAttacker() =>
            Near(new Vector3(0, -1.24f, -0.4f), Resolve(Body(), new Vector3(0, 0, -4.5f), 3.0f));

        [Fact]
        public void ASmallAttacker_HitsALargeTargetLow_OnItsEdgeTowardTheAttacker() =>
            Near(new Vector3(4.0f, -1.24f, 0), Resolve(Body(3.0f, 4.0f), new Vector3(5f, 0, 0), 1.24f));

        [Fact]
        public void WithoutTheOtherActor_TheHitPointIsTheFrontAtTheCarriersCentre() =>
            Near(new Vector3(0, -1.24f, -0.4f), Resolve(Body(), Vector3.Zero, null));

        /// <summary>
        /// Two posed actors: the other actor's placement in the carrier's model space (size and heading included) gives the
        /// direction and its centre's height in the carrier's units.
        /// </summary>
        [Theory]
        [InlineData(3.0f, 1.24f)] // a large attacker (centre 1.0 drawn at 3x): the target's own centre
        [InlineData(0.5f, 0.5f)]  // a small attacker (centre 1.0 drawn at half size): the attacker's
        public void TwoPosedActors_TheOthersPlacementGivesItsOriginAndCentre(float otherScale, float expectedHeight)
        {
            var pose = new SkeletonPoseEvaluator.EvaluatedPose(new[] { Quaternion.Identity }, new[] { Vector3.Zero }, new[] { Vector3.One });
            var otherToCarrier = Matrix4x4.CreateScale(otherScale) * Matrix4x4.CreateRotationY(1.2f) * Matrix4x4.CreateTranslation(4f, 0, 0);
            Near(new Vector3(0.4f, -expectedHeight, 0),
                Skeleton.ResolveHitPoint(Body(), pose, otherToCarrier, Body(centre: 1.0f), pose));
        }

        [Fact]
        public void AnUnknownOtherSkeleton_LeavesTheCarriersCentre()
        {
            var pose = new SkeletonPoseEvaluator.EvaluatedPose(new[] { Quaternion.Identity }, new[] { Vector3.Zero }, new[] { Vector3.One });
            Near(new Vector3(0, -1.24f, 0.4f), Skeleton.ResolveHitPoint(Body(), pose, Matrix4x4.CreateTranslation(0, 0, 2f), null, default));
        }

        /// <summary>
        /// A skeleton too short for references 21 and 44 (522 of 3,247 monster-table models have fewer than 45), or no
        /// skeleton at all: the hit point sits on the carrier's axis at the other actor's centre.
        /// </summary>
        [Fact]
        public void AShortSkeletonOrNone_HitsOnTheAxisAtTheOthersCentre()
        {
            var references = new List<JointReference>();
            for (int i = 0; i < 10; i++) references.Add(new JointReference(0, Vector3.Zero));
            var shortSkeleton = new Skeleton(new List<SkeletonJoint> { new SkeletonJoint(-1, Quaternion.Identity, Vector3.Zero) }, references);
            Near(new Vector3(0, -0.9f, 0), Resolve(shortSkeleton, new Vector3(0, 0, -3f), 0.9f));
            Near(new Vector3(0, -0.9f, 0), Skeleton.ResolveHitPoint(null, [], [], [], new Vector3(0, 0, -3f), 0.9f));
        }

        /// <summary>
        /// References 49 and 50 are placed at the hit point (#718: <c>hit2</c>'s <c>g023</c> at 50 shows at the target's
        /// chest in retail); 48 stays joint 0, the feet, where retail draws the area spells; 21 is the centre.
        /// </summary>
        [Theory]
        [InlineData(49, true)]
        [InlineData(50, true)]
        [InlineData(48, false)]
        [InlineData(21, false)]
        public void TheHitPoint_IsReferences49And50(int reference, bool expected) =>
            Assert.Equal(expected, Skeleton.IsHitPoint(reference));

        [Fact]
        public void ASkeletonWithoutACentre_TakesTheOtherActors() =>
            Near(new Vector3(0, -0.9f, -0.4f), Resolve(Body(centre: 0f), new Vector3(0, 0, -3f), 0.9f));
    }
}
