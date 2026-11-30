// tests/Gordian.Core.Tests/World/RemoteMotionTickTests.cs
using System.Numerics;
using Gordian.Core.World;
using Xunit;

namespace Gordian.Core.Tests.World
{
    /// <summary>
    /// The session tick's part in remote motion (#713): it alone plays the remote characters back, every tick, with or without
    /// a viewport, and keeps the spatial grid on the positions they are at; a viewport reads the playback at its own frame time
    /// (<see cref="WorldEntity.PoseAt"/>) without changing it.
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

        /// <summary>
        /// Plays <paramref name="npc"/> on the 60 Hz tick for <paramref name="seconds"/>; on the timeline it walks 1 yalm per
        /// 0.4 s server update from <see cref="Start"/>, each update arriving when it is due, until <paramref name="lastUpdate"/>
        /// (that one a stop when <paramref name="endsInStop"/>).
        /// </summary>
        private static void Tick(WorldEntity npc, bool onTimeline, double seconds, int lastUpdate = int.MaxValue, bool endsInStop = false)
        {
            int updates = 0;
            for (int tick = 0; tick <= (int)(seconds * 60); tick++)
            {
                double now = Now + (tick / 60.0);
                while (onTimeline && updates <= lastUpdate && Now + (0.4 * updates) <= now)
                {
                    bool moving = !(endsInStop && updates == lastUpdate);
                    npc.AddServerSample(new Vector3(updates, 0f, 0f), isMoving: moving, movTime: 0, direction: 0, Now + (0.4 * updates));
                    updates++;
                }
                npc.AdvanceMotionTo(now);
            }
        }

        [Fact]
        public void AViewportsPose_ChangesNothing()
        {
            var (_, npc) = WalkingNpc();
            npc.AdvanceMotionTo(Now);
            npc.AdvanceMotionTo(Now + 0.5);
            var position = npc.Position;
            float heading = npc.RenderHeadingRadians;

            for (int frame = 1; frame <= 144; frame++) npc.PoseAt(Now + 0.5 + (frame / 144.0));

            Assert.Equal(position, npc.Position);
            Assert.Equal(heading, npc.RenderHeadingRadians);
        }

        /// <summary>
        /// The pose a viewport draws between two ticks is where the tick would have played the character at that moment: on
        /// the server-sample timeline while updates come on time, while one is late (the playback delay growing), and on the
        /// final stretch after a stop (the delay shrinking); and for a character stepping toward its target.
        /// </summary>
        [Theory]
        [InlineData(true, int.MaxValue, false, 3.0)]
        [InlineData(true, 5, false, 2.42)]  // updates stop after 2.0 s: starving at 2.42 s
        [InlineData(true, 5, true, 2.3)]    // the 2.0 s update is a stop: catching up
        [InlineData(false, int.MaxValue, false, 3.0)]
        public void AViewportsPose_IsWhereTheTickWouldPlayIt(bool onTimeline, int lastUpdate, bool endsInStop, double seconds)
        {
            var shown = WalkingNpc().Npc;
            var played = WalkingNpc().Npc;
            Tick(shown, onTimeline, seconds, lastUpdate, endsInStop);
            Tick(played, onTimeline, seconds, lastUpdate, endsInStop);

            double between = Now + seconds + (0.4 / 60.0);
            var pose = shown.PoseAt(between);
            played.AdvanceMotionTo(between);

            Assert.Equal(played.Position.X, pose.Position.X, 4);
            Assert.True(pose.Position.X > shown.Position.X); // ahead of the last tick: smooth between ticks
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
