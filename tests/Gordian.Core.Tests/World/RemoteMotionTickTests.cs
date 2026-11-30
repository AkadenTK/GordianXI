// tests/Gordian.Core.Tests/World/RemoteMotionTickTests.cs
using System.Numerics;
using Gordian.Core.World;
using Xunit;

namespace Gordian.Core.Tests.World
{
    /// <summary>
    /// The session tick's part in remote motion (#713): it plays the remote characters back every tick, with or without a
    /// viewport, and keeps the spatial grid on the positions they are at; a viewport playing them back too never doubles a step.
    /// </summary>
    public class RemoteMotionTickTests
    {
        private const uint LocalId = 1;
        private const double Now = 1000.0;
        private static readonly Vector3 Start = new(0f, 0f, 0f);
        private static readonly Vector3 Away = new(40f, 0f, 0f);

        /// <summary>A spawned monster at <see cref="Start"/>, in the grid there, that the server has just put at <see cref="Away"/>.</summary>
        private static (WorldState World, WorldEntity Monster) WarpedMonster()
        {
            var world = new WorldState();
            var monster = new WorldEntity(100, 100, EntityType.Monster) { Position = Start, IsSpawned = true, Hpp = 100 };
            world.UpsertEntity(monster);
            monster.TargetPosition = Away;
            monster.SnapToTargetPending = true;
            return (world, monster);
        }

        /// <summary>An NPC walking from <see cref="Start"/> toward <see cref="Away"/> at speed 50 (5 yalms a second).</summary>
        private static (WorldState World, WorldEntity Npc) WalkingNpc()
        {
            var world = new WorldState();
            var npc = new WorldEntity(300, 300, EntityType.Npc) { Position = Start, IsSpawned = true, Speed = 50 };
            world.UpsertEntity(npc);
            npc.TargetPosition = Away;
            return (world, npc);
        }

        [Fact]
        public void TheTickPlaysBackRemoteMotion_AndTheGridFollows()
        {
            var (world, monster) = WarpedMonster();

            world.AdvanceRemoteMotion(LocalId, Now);

            Assert.Equal(Away, monster.Position);
            Assert.Contains(monster, world.GetEntitiesInRadius(Away, 5f));
            Assert.DoesNotContain(monster, world.GetEntitiesInRadius(Start, 5f));
        }

        [Fact]
        public void AWalkingCharacter_IsMovedTowardItsTarget_AtItsSpeed()
        {
            var (world, npc) = WalkingNpc();

            for (int i = 0; i <= 60; i++) world.AdvanceRemoteMotion(LocalId, Now + (i / 60.0));

            Assert.Equal(5f, npc.Position.X, 2);
        }

        [Fact]
        public void AViewportPlayingTheSameCharacter_NeverDoublesAStep()
        {
            var (world, npc) = WalkingNpc();

            // A 144 Hz viewport between 60 Hz ticks, and a frame landing on a tick's own moment: one second, five yalms.
            for (int frame = 0; frame <= 144; frame++)
            {
                double now = Now + (frame / 144.0);
                npc.AdvanceMotionTo(now);
                if (frame % 12 == 0) world.AdvanceRemoteMotion(LocalId, now);
                if (frame % 5 == 0) world.AdvanceRemoteMotion(LocalId, now + (1.0 / 288.0));
            }

            Assert.Equal(5f, npc.Position.X, 1);
        }

        /// <summary>
        /// A character on the server-sample timeline (an NPC walking 1 yalm per 0.4 s update) plays back the same whether the
        /// tick alone plays it or a 144 Hz viewport plays it too: same place, same playback delay.
        /// </summary>
        [Fact]
        public void ATimelineCharacter_PlaysTheSame_WithOrWithoutAViewportToo()
        {
            WorldEntity Walker()
            {
                var npc = new WorldEntity(300, 300, EntityType.Npc) { Position = Start, IsSpawned = true, Speed = 40 };
                for (int i = 0; i <= 10; i++) npc.AddServerSample(new Vector3(i, 0f, 0f), isMoving: true, movTime: 0, direction: 0, Now + (0.4 * i));
                return npc;
            }
            var tickOnly = Walker();
            var both = Walker();

            for (int frame = 0; frame <= 144 * 3; frame++)
            {
                double now = Now + (frame / 144.0);
                if (frame % 12 == 0) { tickOnly.AdvanceMotionTo(now); both.AdvanceMotionTo(now); }
                both.AdvanceMotionTo(now + (1.0 / 288.0));
            }

            Assert.Equal(tickOnly.PlaybackDelaySeconds, both.PlaybackDelaySeconds, 2);
            Assert.InRange(both.Position.X - tickOnly.Position.X, -0.05f, 0.05f);
            Assert.True(tickOnly.Position.X > 2f); // it walked
        }

        [Fact]
        public void ARemovedCharacter_IsNotReAddedToTheGrid()
        {
            var (world, monster) = WarpedMonster();
            world.RemoveEntity(monster.ServerId);

            world.AdvanceRemoteMotion(LocalId, Now);

            Assert.DoesNotContain(monster, world.GetEntitiesInRadius(Away, 5f));
            Assert.DoesNotContain(monster, world.GetEntitiesInRadius(Start, 5f));
        }

        [Fact]
        public void TheLocalPlayer_AndACharacterAnEventPlaces_AreLeftAlone()
        {
            var world = new WorldState();
            var self = new PlayerEntity(LocalId, 1) { Position = Start, IsSpawned = true };
            var placed = new WorldEntity(200, 200, EntityType.Npc) { Position = Start, IsSpawned = true, EventPose = new EventPose(Start, 0f, 0f) };
            foreach (var entity in new[] { self, placed })
            {
                world.UpsertEntity(entity);
                entity.TargetPosition = Away;
                entity.SnapToTargetPending = true;
            }

            world.AdvanceRemoteMotion(LocalId, Now);

            Assert.Equal(Start, self.Position);
            Assert.Equal(Start, placed.Position);
        }
    }
}
