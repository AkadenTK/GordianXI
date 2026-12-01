// tests/Gordian.Core.Tests/World/Collision/EntityBumpRadiusTests.cs
using System.Numerics;
using System.Threading;
using Gordian.Core.Resources.Models;
using Gordian.Core.Resources.Tables;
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
        /// <summary>The player of the retail runs: a large Hume male (reach 0.4), drawn at Hume's large <c>info</c> byte, 105 (#717).</summary>
        private static readonly float HumeLarge = EntityBumpCollision.RadiusOf(0.4f, 1.05f);

        /// <summary>
        /// The predicted contact distance against the first stop retail measured. Retail stops at the first step at or past
        /// the contact (0 to +0.032 over 27 runs); the slack below allows for 0.8 being a hair over the fit (k &lt;= 0.7988).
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
        [InlineData(0.8f, 0.96f, 0.949f)]  // Rabao's Angry Goat, a Galka NPC sent as GraphSize 2, at the medium Galka byte (0.949-0.961)
        public void Contact_MatchesRetailFirstStop(float reach, float scale, float firstStop)
        {
            float contact = HumeLarge + EntityBumpCollision.RadiusOf(reach, scale);
            Assert.InRange(firstStop - contact, -0.01f, 0.034f);
        }

        [Fact]
        public void ElvaanMale_StopsAtTheAdamantoise_WhereRetailDoes()
        {
            // Relogged as an Elvaan male, medium build (reach 0.3985 on joint 52, info byte 100): 3.680-3.714 from the Adamantoise model.
            float contact = EntityBumpCollision.RadiusOf(0.3985f, 1.0f) + EntityBumpCollision.RadiusOf(4.2f, 1.0f);
            Assert.InRange(3.680f - contact, -0.01f, 0.034f);
        }

        [Theory]
        [InlineData(0, 0.85f)]
        [InlineData(1, 1.00f)]
        [InlineData(2, 1.15f)]
        [InlineData(3, 1.40f)]
        public void FixedModel_TakesItsInfoScaleForItsGraphSize(byte graphSize, float scale)
        {
            var dats = new TestModelDats().Monster(783, EntityModelTestData.MonsterDat(4.0f));
            var fafnir = new WorldEntity(100, 100, EntityType.Monster) { GraphSize = graphSize, Appearance = { ModelId = 783 } };
            dats.ReadBodiesOf(fafnir);
            Assert.Equal(0.8f * 4.0f * scale, EntityBumpCollision.RadiusOf(fafnir, dats.Bodies), 3);
        }

        [Fact]
        public void Player_TakesItsRacesReach_AndItsRacesSizeForItsBuild()
        {
            var dats = new TestModelDats().Race(CharacterRace.HumeMale, 0.4f, new byte[] { 95, 100, 105, 0 });
            var player = new PlayerEntity(1, 1) { GraphSize = 2, Appearance = { GrapIdTable = EntityModelTestData.Look(CharacterRace.HumeMale) } };
            dats.ReadBodiesOf(player);
            Assert.Equal(0.8f * 0.4f * 1.05f, EntityBumpCollision.RadiusOf(player, dats.Bodies), 3);
        }

        [Fact]
        public void RaceModelNpc_TakesItsRacesMediumSize()
        {
            // Rabao's Angry Goat: sent as GraphSize 2, it stops the player at the medium Galka byte (#470, #717).
            var dats = new TestModelDats().Race(CharacterRace.Galka, 0.8f, new byte[] { 92, 96, 100, 1 });
            var galkaNpc = new WorldEntity(5, 5, EntityType.Npc) { GraphSize = 2, Appearance = { GrapIdTable = EntityModelTestData.Look(CharacterRace.Galka) } };
            dats.ReadBodiesOf(galkaNpc);
            Assert.Equal(0.8f * 0.8f * 0.96f, EntityBumpCollision.RadiusOf(galkaNpc, dats.Bodies), 3);
        }

        [Fact]
        public void ModelWithNoReach_HasNoRadius()
        {
            // Ultima: the stop is the other character's radius alone.
            var dats = new TestModelDats().Monster(1075, EntityModelTestData.MonsterDat(0f));
            var ultima = new WorldEntity(7, 7, EntityType.Monster) { GraphSize = 1, Appearance = { ModelId = 1075 } };
            dats.ReadBodiesOf(ultima);
            Assert.Equal(0f, EntityBumpCollision.RadiusOf(ultima, dats.Bodies));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void FixedModelWithoutBodies_FallsBackToItsSizeClass(byte graphSize)
        {
            var monster = new WorldEntity(100, 100, EntityType.Monster) { GraphSize = graphSize, Appearance = { ModelId = 300 } };
            Assert.Equal(EntityBumpCollision.UnloadedModelRadius(graphSize), EntityBumpCollision.RadiusOf(monster, null));
        }

        [Fact]
        public void RaceModelWithoutBodies_FallsBackToAHumesRadius()
        {
            var player = new PlayerEntity(1, 1) { GraphSize = 0, Appearance = { GrapIdTable = EntityModelTestData.Look(CharacterRace.Galka) } };
            Assert.Equal(EntityBumpCollision.UnloadedCharacterRadius, EntityBumpCollision.RadiusOf(player, null), 3);
            Assert.Equal(EntityBumpCollision.UnloadedCharacterRadius, EntityBumpCollision.RadiusOf(new WorldEntity(5, 5, EntityType.Npc), null), 3);
        }

        [Fact]
        public void SkeletonWithoutReference44_FallsBack()
        {
            var noReference = new Skeleton(new[] { new SkeletonJoint(-1, Quaternion.Identity, Vector3.Zero) });
            var dats = new TestModelDats().Monster(300, EntityModelTestData.SkeletonSection(noReference));
            var mandragora = new WorldEntity(8, 8, EntityType.Monster) { GraphSize = 1, Appearance = { ModelId = 300 } };
            dats.ReadBodiesOf(mandragora);
            Assert.Equal(EntityBumpCollision.UnloadedModelRadius(1), EntityBumpCollision.RadiusOf(mandragora, dats.Bodies));
        }

        [Fact]
        public void BodyStillBeingRead_IsNotWaitedFor_AndCountsOnceRead()
        {
            using var gate = new ManualResetEventSlim(false);
            var dats = new TestModelDats { Gate = gate }.Monster(783, EntityModelTestData.MonsterDat(4.0f));
            var fafnir = new WorldEntity(100, 100, EntityType.Monster) { GraphSize = 1, Appearance = { ModelId = 783 } };

            Assert.Equal(EntityBumpCollision.UnloadedModelRadius(1), EntityBumpCollision.RadiusOf(fafnir, dats.Bodies));
            Assert.True(SpinWait.SpinUntil(() => dats.Asks == 1, TimeSpan.FromSeconds(5))); // started on a worker, held at the gate
            Assert.Equal(0, dats.Reads);

            gate.Set();
            dats.ReadBodiesOf(fafnir);
            Assert.Equal(0.8f * 4.0f, EntityBumpCollision.RadiusOf(fafnir, dats.Bodies), 3);
        }

        /// <summary>
        /// A session with no viewport (#713): nothing draws or builds a model, and the bump still stops a large Hume walking
        /// into Fafnir at GraphSize 3 where retail does, from the bodies alone.
        /// </summary>
        [Fact]
        public void WalkingIn_WithNoRenderer_StopsAtTheContact_OfALargeModel()
        {
            var dats = new TestModelDats().Monster(783, EntityModelTestData.MonsterDat(4.0f)).Race(CharacterRace.HumeMale, 0.4f);
            var world = new WorldState { ModelBodies = dats.Bodies };
            var self = new PlayerEntity(1, 1) { GraphSize = 2, IsSpawned = true, Appearance = { GrapIdTable = EntityModelTestData.Look(CharacterRace.HumeMale) } };
            world.UpsertEntity(self);
            var fafnir = new WorldEntity(100, 100, EntityType.Monster)
            {
                GraphSize = 3, Appearance = { ModelId = 783 }, Position = new Vector3(10f, 0, 0), IsSpawned = true, Hpp = 100,
            };
            world.UpsertEntity(fafnir);
            dats.ReadBodiesOf(self, fafnir);

            // Retail's !speed 10 step: the first step that would reach the contact is refused.
            var bump = new EntityBumpCollision();
            const float Step = 0.034f;
            var position = Vector3.Zero;
            while (bump.TryMove(world, self, position, position + new Vector3(Step, 0, 0), 1.0f / 60.0f) && position.X < 10f)
            {
                position += new Vector3(Step, 0, 0);
                self.Position = position;
            }
            float contact = EntityBumpCollision.RadiusOf(self, dats.Bodies) + EntityBumpCollision.RadiusOf(fafnir, dats.Bodies);
            Assert.InRange(10f - position.X, contact, contact + Step);
            Assert.InRange(contact, 4.80f, 4.84f); // retail's first stop 4.834
        }

        /// <summary>
        /// A monster the server warps next to the player (LandSandBoat <c>setPos</c>, 2026-11-29) blocks once the session tick
        /// has played the warp back and moved its grid cell (#713).
        /// </summary>
        [Fact]
        public void WalkingIn_ToAMonsterThatWarped_WithNoRenderer_Stops()
        {
            var dats = new TestModelDats().Monster(400, EntityModelTestData.MonsterDat(4.2f)).Race(CharacterRace.HumeMale, 0.4f);
            var world = new WorldState { ModelBodies = dats.Bodies };
            var self = new PlayerEntity(1, 1) { GraphSize = 2, IsSpawned = true, Appearance = { GrapIdTable = EntityModelTestData.Look(CharacterRace.HumeMale) } };
            world.UpsertEntity(self);
            var adamantoise = new WorldEntity(100, 100, EntityType.Monster)
            {
                GraphSize = 1, Appearance = { ModelId = 400 }, Position = new Vector3(-40f, 0, 0), IsSpawned = true, Hpp = 100,
            };
            world.UpsertEntity(adamantoise);
            dats.ReadBodiesOf(self, adamantoise);
            adamantoise.TargetPosition = new Vector3(10f, 0, 0);
            adamantoise.SnapToTargetPending = true;

            world.AdvanceRemoteMotion(self.ServerId, 1000.0);
            var bump = new EntityBumpCollision();
            var position = Vector3.Zero;
            while (bump.TryMove(world, self, position, position + new Vector3(0.034f, 0, 0), 1.0f / 60.0f) && position.X < 10f)
            {
                position += new Vector3(0.034f, 0, 0);
                self.Position = position;
            }
            Assert.InRange(10f - position.X, 3.69f, 3.73f); // retail's first stop against the Adamantoise: 3.700-3.718
        }
    }
}
