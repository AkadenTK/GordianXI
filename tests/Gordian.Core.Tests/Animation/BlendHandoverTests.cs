// tests/Gordian.Core.Tests/Animation/BlendHandoverTests.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Gordian.Core.Animation;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Core.Tests.Resources;
using Xunit;

namespace Gordian.Core.Tests.Animation
{
    /// <summary>
    /// A step that starts while the previous step is still blending in blends out of the pose on screen, not out of the
    /// previous step's clip at full weight (#969: the turn routine's 15-tick walk step has a 30-tick blend-in, so its idle
    /// step takes over with the walk half blended in; retail shows a small shuffle, GordianXI showed a full stride).
    /// </summary>
    public class BlendHandoverTests
    {
        private const float Tick = 1f / 60f;
        private const float WalkDegrees = 60f;

        private static Skeleton TwoJoints() => new(new[]
        {
            new SkeletonJoint(-1, Quaternion.Identity, Vector3.Zero),
            new SkeletonJoint(0, Quaternion.Identity, new Vector3(0, -0.5f, 0)),
        });

        /// <summary>A clip holding joint 1 turned about Y by <paramref name="degrees"/>.</summary>
        private static AnimationClip Held(string name, float degrees)
        {
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180f);
            var tracks = new Dictionary<int, BoneAnimationTrack>
            {
                [1] = new BoneAnimationTrack { JointIndex = 1, Rotations = Enumerable.Repeat(turn, 31).ToArray(), Translations = new Vector3[31] },
            };
            return new AnimationClip { Name = name, NumFrames = 31, KeyFrameDuration = 1f / 15f, Tracks = tracks };
        }

        private static float JointDegrees(EntityAnimationState state, Skeleton skeleton)
        {
            var rot = state.EvaluatePose(skeleton).Rotations[1];
            return 2f * MathF.Acos(Math.Clamp(MathF.Abs(rot.W), 0f, 1f)) * 180f / MathF.PI;
        }

        [Fact]
        public void AStepStartingMidBlend_BlendsOutOfThePoseOnScreen()
        {
            var model = new EntityModel { Name = "Turner" };
            model.Animations["idl"] = Held("idl", 0f);
            model.Animations["wlk"] = Held("wlk", WalkDegrees);
            // @tl0's shape (ROM/37/31): wlk? for 15 ticks, then idl? for 240, both blending in over 30, turn flag 0x10.
            model.RawMotionRoutines["@tl0"] = MotionRoutineDecoder.Decode(MotionRoutineBuilder.Routine(255,
                MotionRoutineBuilder.PlayClip("wlk?", 15, 48, 30, 0, 0x1001),
                MotionRoutineBuilder.PlayClip("idl?", 240, 240, 30, 0, 0x1001)), "@tl0")!;
            model.RebuildMotionRoutines();
            var skeleton = TwoJoints();

            var state = new EntityAnimationState();
            state.Advance(0f, AnimationCategory.Idle, 0, model);
            state.EnqueueAction(new ActionRequest { Motion = ActionMotion.EventMotion, Routine = "@tl0", ReceivedTimestamp = Stopwatch.GetTimestamp() });

            var angles = new List<float>();
            for (int tick = 0; tick < 60; tick++)
            {
                state.Advance(Tick, AnimationCategory.Idle, 0, model);
                angles.Add(JointDegrees(state, skeleton));
            }

            // The walk never comes in past the share its 30-tick blend reached in its 15-tick step, about half.
            Assert.InRange(angles.Max(), WalkDegrees * 0.4f, WalkDegrees * 0.6f);
            // And the pose moves smoothly through the handover: no frame jumps.
            for (int i = 1; i < angles.Count; i++) Assert.True(MathF.Abs(angles[i] - angles[i - 1]) < 3f, $"tick {i}: {angles[i - 1]:0.0} -> {angles[i]:0.0}");
        }
    }
}
