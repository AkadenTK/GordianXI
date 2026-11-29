// src/Gordian.Core/Resources/Models/Skeleton.cs
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using Gordian.Core.Resources.Graphics;

namespace Gordian.Core.Resources.Models
{
    /// <summary>
    /// Represents an individual bone or joint within an FFXI skeleton hierarchy.
    /// Skeleton and joint hierarchy structures referenced from xi-model-viewer (https://github.com/vekien/xi-model-viewer).
    /// </summary>
    public sealed class SkeletonJoint
    {
        public int Parent { get; }
        public Quaternion Rotation { get; }
        public Vector3 Translation { get; }

        public SkeletonJoint(int parent, Quaternion rotation, Vector3 translation)
        {
            Parent = parent;
            Rotation = rotation;
            Translation = translation;
        }

        public override string ToString() => $"Joint (Parent: {Parent}, Trans: {Translation}, Rot: {Rotation})";
    }

    /// <summary>
    /// Named attachment reference point into the skeleton (e.g., weapon grips, hands, head).
    /// </summary>
    public readonly record struct JointReference(ushort Index, Vector3 Offset);

    /// <summary>
    /// Complete skeletal structure containing joint nodes and socket references.
    /// </summary>
    public sealed class Skeleton
    {
        public IReadOnlyList<SkeletonJoint> Joints { get; }
        public IReadOnlyList<JointReference> References { get; }

        public Skeleton(IReadOnlyList<SkeletonJoint> joints, IReadOnlyList<JointReference>? references = null)
        {
            Joints = joints ?? Array.Empty<SkeletonJoint>();
            References = references ?? Array.Empty<JointReference>();
        }

        public int Count => Joints.Count;

        /// <summary>
        /// The skeleton reference that marks the edge of the body for the bump between characters (#470): reference 44, the
        /// 45th after the joints. On almost every model it hangs on joint 0 at (0, 0, -L); Elvaan male's hangs on joint 52.
        /// Retail measurement (#470, 2026-11-28, the retail client against LandSandBoat): the stop between two characters is
        /// 0.8 times the sum of each one's <see cref="BodyReach"/> times its size scale, over 27 walk-ins. **Beyond
        /// xi-model-viewer**, which lists the references but names none of them.
        /// </summary>
        public const int BodyReferenceIndex = 44;

        private float _bodyReach = float.NaN;

        /// <summary>
        /// How far reference <see cref="BodyReferenceIndex"/> lies from the model origin across the ground (X and Z, yalms)
        /// in bind pose, joint translations and rotations included (#470): Fafnir 4.0, Behemoth 6.028 (joint 0 at z -1.028),
        /// Adamantoise 4.2, Hume 0.4, Elvaan male 0.399, Ultima 0. Null when the skeleton has no such reference. Worked out on
        /// first use and kept.
        /// </summary>
        public float? BodyReach
        {
            get
            {
                if (References.Count <= BodyReferenceIndex || Joints.Count == 0) return null;
                float reach = Volatile.Read(ref _bodyReach);
                if (float.IsNaN(reach))
                {
                    var pose = SkeletonPoseEvaluator.ComputeBindPose(this);
                    var point = ResolveJointReference(this, pose.Translations, pose.Rotations, pose.Scales, BodyReferenceIndex);
                    reach = MathF.Sqrt((point.X * point.X) + (point.Z * point.Z));
                    Volatile.Write(ref _bodyReach, reach);
                }
                return reach;
            }
        }

        /// <summary>
        /// Position of skeleton joint reference <paramref name="referenceIndex"/> in model space for a posed skeleton:
        /// the reference's joint plus its offset (scaled and turned by the joint). Returns the model origin when the
        /// skeleton has no such reference or the pose lacks the joint.
        /// </summary>
        public static Vector3 ResolveJointReference(
            Skeleton? skeleton,
            ReadOnlySpan<Vector3> translations,
            ReadOnlySpan<Quaternion> rotations,
            ReadOnlySpan<Vector3> scales,
            int referenceIndex)
        {
            if (skeleton == null || referenceIndex < 0 || referenceIndex >= skeleton.References.Count) return Vector3.Zero;
            var reference = skeleton.References[referenceIndex];
            int joint = reference.Index;
            if (joint >= translations.Length) return Vector3.Zero;
            Vector3 offset = reference.Offset * (joint < scales.Length ? scales[joint] : Vector3.One);
            if (joint < rotations.Length) offset = Vector3.Transform(offset, rotations[joint]);
            return translations[joint] + offset;
        }

        /// <summary>
        /// The model-space rotation of the joint skeleton reference <paramref name="referenceIndex"/> hangs on, for a posed
        /// skeleton: what a generator held in the hand turns with (attach type SourceActorWeapon, as xi-model-viewer
        /// <c>ui/js/particle/runtime.js</c> reads the grip's position and orientation). Identity when there is no such reference.
        /// </summary>
        public static Quaternion ResolveJointReferenceRotation(Skeleton? skeleton, ReadOnlySpan<Quaternion> rotations, int referenceIndex)
        {
            if (skeleton == null || referenceIndex < 0 || referenceIndex >= skeleton.References.Count) return Quaternion.Identity;
            int joint = skeleton.References[referenceIndex].Index;
            return joint < rotations.Length ? rotations[joint] : Quaternion.Identity;
        }
    }
}
