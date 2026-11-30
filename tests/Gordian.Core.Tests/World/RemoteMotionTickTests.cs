// tests/Gordian.Core.Tests/World/RemoteMotionTickTests.cs
using System.Numerics;
using Gordian.Core.World;
using Xunit;

namespace Gordian.Core.Tests.World
{
    /// <summary>
    /// The session tick's part in remote motion (#713): with no viewport playing a world back it moves the remote characters
    /// itself, and either way it keeps the spatial grid on the positions they are at.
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

        [Fact]
        public void WithNoViewport_TheTickPlaysBackRemoteMotion_AndTheGridFollows()
        {
            var (world, monster) = WarpedMonster();

            world.AdvanceRemoteMotion(LocalId, 1f / 60f, Now);

            Assert.Equal(Away, monster.Position);
            Assert.Contains(monster, world.GetEntitiesInRadius(Away, 5f));
            Assert.DoesNotContain(monster, world.GetEntitiesInRadius(Start, 5f));
        }

        [Fact]
        public void WhileAViewportPlaysTheWorld_TheTickLeavesMotionToIt_ButMovesTheGrid()
        {
            var (world, monster) = WarpedMonster();
            world.NoteViewportMotion(Now - 0.02);

            world.AdvanceRemoteMotion(LocalId, 1f / 60f, Now);
            Assert.Equal(Start, monster.Position);

            // The viewport's frame moves it; the next tick puts it in its new cell.
            monster.InterpolatePosition(1f / 60f, Now);
            world.AdvanceRemoteMotion(LocalId, 1f / 60f, Now + 0.016);
            Assert.Contains(monster, world.GetEntitiesInRadius(Away, 5f));
        }

        [Fact]
        public void AViewportThatStoppedDrawing_HandsMotionBackToTheTick()
        {
            var (world, monster) = WarpedMonster();
            world.NoteViewportMotion(Now - WorldState.ViewportMotionTimeoutSeconds - 0.1);

            world.AdvanceRemoteMotion(LocalId, 1f / 60f, Now);

            Assert.Equal(Away, monster.Position);
        }

        [Fact]
        public void AViewportThatLetsTheWorldGo_HandsMotionBackAtOnce()
        {
            var (world, monster) = WarpedMonster();
            world.NoteViewportMotion(Now - 0.02);
            world.ReleaseViewportMotion();

            world.AdvanceRemoteMotion(LocalId, 1f / 60f, Now);

            Assert.Equal(Away, monster.Position);
        }

        [Fact]
        public void ARemovedCharacter_IsNotPutBackInTheGrid()
        {
            var (world, monster) = WarpedMonster();
            world.RemoveEntity(monster.ServerId);

            world.AdvanceRemoteMotion(LocalId, 1f / 60f, Now);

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

            world.AdvanceRemoteMotion(LocalId, 1f / 60f, Now);

            Assert.Equal(Start, self.Position);
            Assert.Equal(Start, placed.Position);
        }

        [Fact]
        public void AWalkingCharacter_IsMovedTowardItsTarget_AtItsSpeed()
        {
            var world = new WorldState();
            var npc = new WorldEntity(300, 300, EntityType.Npc) { Position = Start, IsSpawned = true, Speed = 50 };
            world.UpsertEntity(npc);
            npc.TargetPosition = Away;

            for (int i = 0; i < 60; i++) world.AdvanceRemoteMotion(LocalId, 1f / 60f, Now + (i / 60.0));

            Assert.Equal(5f, npc.Position.X, 2); // 5 yalms a second at speed 50
        }
    }
}
