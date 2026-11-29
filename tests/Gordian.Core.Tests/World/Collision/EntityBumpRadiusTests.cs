// tests/Gordian.Core.Tests/World/Collision/EntityBumpRadiusTests.cs
using System.Numerics;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Models;
using Gordian.Core.Tests.Resources;
using Gordian.Core.World;
using Gordian.Core.World.Collision;
using Xunit;

namespace Gordian.Core.Tests.World.Collision
{
    /// <summary>
    /// The bump radius of a character: 0.8 x its skeleton's reference 44 reach x its size scale (#470). The first stops are
    /// the retail ones a large Hume male player measured walking in at <c>!speed 10</c> (about 0.034 a frame), 2026-11-28.
    /// </summary>
    public class EntityBumpRadiusTests
    {
        /// <summary>The player of the retail runs: a large Hume male (reach 0.4), drawn at <see cref="PlayerSizeScale.Large"/>.</summary>
        private static readonly float HumeLarge = EntityBumpCollision.RadiusOf(0.4f, PlayerSizeScale.Large);

        /// <summary>
        /// The predicted contact distance against the first stop retail measured. Retail stops at the first step at or past
        /// the contact (0 to +0.032 over 27 runs); the slack below allows for 0.8 being a hair over the fit (k &lt;= 0.7988) and
        /// <see cref="PlayerSizeScale.Large"/> (1.06) over Hume's own large <c>info</c> byte (105).
        /// </summary>
        [Theory]
        [InlineData(4.0f, 0.85f, 3.075f)]  // Fafnir 783, GraphSize 0
        [InlineData(4.0f, 1.00f, 3.544f)]  // Fafnir, GraphSize 1 (3.544-3.556 from four sides)
        [InlineData(4.0f, 1.15f, 4.028f)]  // Fafnir, GraphSize 2
        [InlineData(4.0f, 1.40f, 4.834f)]  // Fafnir, GraphSize 3
        [InlineData(6.028f, 1.0f, 5.156f)] // Behemoth 404 (5.156-5.172)
        [InlineData(4.2f, 1.0f, 3.700f)]   // Adamantoise 400 (3.700-3.718)
        [InlineData(1.7f, 1.0f, 1.697f)]   // Omega 1077
        [InlineData(0f, 1.0f, 0.353f)]     // Ultima 1075: the player's radius alone
        [InlineData(1.0f, 1.0f, 1.150f)]   // Orc 612
        [InlineData(0.4f, 1.0f, 0.674f)]   // Rabbit 270
        [InlineData(0.2f, 1.0f, 0.509f)]   // Mandragora 300
        public void Contact_MatchesRetailFirstStop(float reach, float scale, float firstStop)
        {
            float contact = HumeLarge + EntityBumpCollision.RadiusOf(reach, scale);
            Assert.InRange(firstStop - contact, -0.01f, 0.034f);
        }

        [Fact]
        public void ElvaanMale_StopsAtTheAdamantoise_WhereRetailDoes()
        {
            // Relogged as an Elvaan male, medium build (reach 0.3985 on joint 52): 3.680-3.714 from the Adamantoise model.
            float contact = EntityBumpCollision.RadiusOf(0.3985f, PlayerSizeScale.Medium) + EntityBumpCollision.RadiusOf(4.2f, 1.0f);
            Assert.InRange(3.680f - contact, -0.01f, 0.034f);
        }

        [Theory]
        [InlineData(0, 0.85f)]
        [InlineData(1, 1.00f)]
        [InlineData(2, 1.15f)]
        [InlineData(3, 1.40f)]
        public void FixedModel_TakesItsInfoScaleForItsGraphSize(byte graphSize, float scale)
        {
            var fafnir = new WorldEntity(100, 100, EntityType.Monster) { GraphSize = graphSize, Appearance = { ModelId = 783 } }
                .WithDrawnModel(EntityModelTestData.MonsterModel(4.0f));
            Assert.Equal(0.8f * 4.0f * scale, EntityBumpCollision.RadiusOf(fafnir), 3);
        }

        [Fact]
        public void Player_TakesItsBuildScale()
        {
            var player = new PlayerEntity(1, 1) { GraphSize = 2 }.WithDrawnModel(EntityModelTestData.CharacterModel(0.4f));
            Assert.Equal(0.8f * 0.4f * PlayerSizeScale.Large, EntityBumpCollision.RadiusOf(player), 3);
        }

        [Fact]
        public void RaceModelNpc_IsScaledByOne()
        {
            var galkaNpc = new WorldEntity(5, 5, EntityType.Npc) { GraphSize = 2 }.WithDrawnModel(EntityModelTestData.CharacterModel(0.8f));
            Assert.Equal(0.64f, EntityBumpCollision.RadiusOf(galkaNpc), 3);
        }

        [Fact]
        public void ModelWithNoReach_HasNoRadius()
        {
            // Ultima: the stop is the other character's radius alone.
            var ultima = new WorldEntity(7, 7, EntityType.Monster) { GraphSize = 1, Appearance = { ModelId = 1075 } }
                .WithDrawnModel(EntityModelTestData.MonsterModel(0f));
            Assert.Equal(0f, EntityBumpCollision.RadiusOf(ultima));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void UnbuiltFixedModel_FallsBackToItsSizeClass(byte graphSize)
        {
            var monster = new WorldEntity(100, 100, EntityType.Monster) { GraphSize = graphSize, Appearance = { ModelId = 300 } };
            Assert.Equal(EntityBumpCollision.UnloadedModelRadius(graphSize), EntityBumpCollision.RadiusOf(monster));
        }

        [Fact]
        public void UnbuiltRaceModel_FallsBackToAHumesRadius()
        {
            Assert.Equal(EntityBumpCollision.UnloadedCharacterRadius * PlayerSizeScale.Small,
                EntityBumpCollision.RadiusOf(new PlayerEntity(1, 1) { GraphSize = 0 }), 3);
            Assert.Equal(EntityBumpCollision.UnloadedCharacterRadius, EntityBumpCollision.RadiusOf(new WorldEntity(5, 5, EntityType.Npc)), 3);
        }

        [Fact]
        public void SkeletonWithoutReference44_FallsBack()
        {
            var noReach = new WorldEntity(8, 8, EntityType.Monster) { GraphSize = 1, Appearance = { ModelId = 300 } }
                .WithDrawnModel(new EntityModel { Skeleton = new Skeleton(new[] { new SkeletonJoint(-1, Quaternion.Identity, Vector3.Zero) }) });
            Assert.Equal(EntityBumpCollision.UnloadedModelRadius(1), EntityBumpCollision.RadiusOf(noReach));
        }

        [Fact]
        public void ModelStillBuilding_IsNeitherBuiltNorWaitedFor()
        {
            int builds = 0;
            var entry = new ResourceManager.CachedEntityModel(() => { builds++; return EntityModelTestData.MonsterModel(4.0f); }, "test");
            var fafnir = new WorldEntity(100, 100, EntityType.Monster) { GraphSize = 1, Appearance = { ModelId = 783 } }.WithModelEntry(entry);

            Assert.Equal(EntityBumpCollision.UnloadedModelRadius(1), EntityBumpCollision.RadiusOf(fafnir));
            Assert.Equal(0, builds);
        }

        [Fact]
        public void ModelTheCacheDropped_FallsBack()
        {
            var entry = new ResourceManager.CachedEntityModel(EntityModelTestData.MonsterModel(4.0f)) { IsReleased = true };
            var fafnir = new WorldEntity(100, 100, EntityType.Monster) { GraphSize = 1, Appearance = { ModelId = 783 } }.WithModelEntry(entry);
            Assert.Equal(EntityBumpCollision.UnloadedModelRadius(1), EntityBumpCollision.RadiusOf(fafnir));
        }

        [Theory]
        [InlineData(12f, -10f, 0f, true)] // at the edge, far below: height does not count
        [InlineData(6f, 0f, -6f, true)]
        [InlineData(9f, 0f, 9f, false)]
        public void SearchRadius_IsMeasuredAcrossTheGround(float dx, float dy, float dz, bool within)
        {
            var player = new Vector3(100f, -5f, 200f);
            Assert.Equal(within, EntityBumpCollision.IsWithinSearchRadius(player + new Vector3(dx, dy, dz), player));
        }

        [Fact]
        public void WalkingIn_StopsAtTheContact_OfALargeModel()
        {
            // Fafnir at GraphSize 3 (contact about 4.82) walked into at retail's !speed 10 step: the first step that would reach
            // the contact is refused.
            var world = new WorldState();
            var self = new PlayerEntity(1, 1) { GraphSize = 2, IsSpawned = true }.WithDrawnModel(EntityModelTestData.CharacterModel(0.4f));
            world.UpsertEntity(self);
            var fafnir = new WorldEntity(100, 100, EntityType.Monster)
            {
                GraphSize = 3, Appearance = { ModelId = 783 }, Position = new Vector3(10f, 0, 0), IsSpawned = true, Hpp = 100,
            }.WithDrawnModel(EntityModelTestData.MonsterModel(4.0f));
            world.UpsertEntity(fafnir);

            var bump = new EntityBumpCollision();
            const float Step = 0.034f;
            var position = Vector3.Zero;
            while (bump.TryMove(world, self, position, position + new Vector3(Step, 0, 0), 1.0f / 60.0f) && position.X < 10f)
            {
                position += new Vector3(Step, 0, 0);
                self.Position = position;
            }
            float contact = EntityBumpCollision.RadiusOf(self) + EntityBumpCollision.RadiusOf(fafnir);
            Assert.InRange(10f - position.X, contact, contact + Step);
            Assert.InRange(contact, 4.80f, 4.84f); // retail's first stop 4.834
        }
    }
}
