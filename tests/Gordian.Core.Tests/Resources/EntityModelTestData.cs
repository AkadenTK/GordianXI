// tests/Gordian.Core.Tests/Resources/EntityModelTestData.cs
using System.Collections.Generic;
using System.Numerics;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Models;
using Gordian.Core.World;

namespace Gordian.Core.Tests.Resources
{
    /// <summary>
    /// Gives a test entity a built model the way the renderer does (its model binding), and builds skeletons shaped like the
    /// retail ones around reference 44, the body reach of the bump (#470).
    /// </summary>
    internal static class EntityModelTestData
    {
        /// <summary>Joint 0's bind rotation on every retail model read for #470: a quarter turn about Y.</summary>
        private static readonly Quaternion RootRotation = new(0f, 0.7071068f, 0f, -0.7071068f);

        /// <summary>Binds <paramref name="model"/> to the entity as its drawn model, built; returns the entity.</summary>
        public static T WithDrawnModel<T>(this T entity, EntityModel model) where T : WorldEntity =>
            entity.WithModelEntry(new ResourceManager.CachedEntityModel(model));

        /// <summary>Binds a cache entry to the entity as the renderer does, built or not; returns the entity.</summary>
        public static T WithModelEntry<T>(this T entity, ResourceManager.CachedEntityModel entry) where T : WorldEntity
        {
            entity.ModelBinding = new EntityModelBinding(null!, 0, entity.Appearance.ModelId, null, entry);
            return entity;
        }

        /// <summary>
        /// A skeleton whose reference 44 hangs on joint 0 at (0, 0, <paramref name="offsetZ"/>), with joint 0 translated
        /// <paramref name="rootZ"/> along its own Z: the shape of nearly every retail model's (Behemoth 404: -5 and -1.028).
        /// </summary>
        public static Skeleton BodySkeleton(float offsetZ, float rootZ = 0f)
        {
            var joints = new List<SkeletonJoint> { new SkeletonJoint(-1, RootRotation, new Vector3(0f, 0f, rootZ)) };
            return new Skeleton(joints, References(new JointReference(0, new Vector3(0f, 0f, offsetZ))));
        }

        /// <summary>
        /// A fixed model (a monster) with a <see cref="BodySkeleton"/> of reach <paramref name="reach"/> and the retail
        /// monster size scales 85 / 100 / 115 / 140.
        /// </summary>
        public static EntityModel MonsterModel(float reach) => new EntityModel
        {
            Skeleton = BodySkeleton(-reach),
            SizeScales = new[] { 0.85f, 1.0f, 1.15f, 1.4f },
        };

        /// <summary>A race model (a player or an NPC that looks like one) with a <see cref="BodySkeleton"/> of reach <paramref name="reach"/>.</summary>
        public static EntityModel CharacterModel(float reach) => new EntityModel { Skeleton = BodySkeleton(-reach), IsCharacter = true };

        /// <summary>45 references, the last one (index 44) <paramref name="body"/>, the others on joint 0 with no offset.</summary>
        public static List<JointReference> References(JointReference body)
        {
            var references = new List<JointReference>();
            for (int i = 0; i < Skeleton.BodyReferenceIndex; i++) references.Add(new JointReference(0, Vector3.Zero));
            references.Add(body);
            return references;
        }
    }
}
