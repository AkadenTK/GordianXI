// tests/Gordian.Engine.Tests/World/SessionRemoteMotionTests.cs
using System;
using System.Numerics;
using Gordian.Core.Network;
using Gordian.Core.World;
using Gordian.Engine.Sessions;
using Xunit;

namespace Gordian.Engine.Tests.World
{
    /// <summary>
    /// A session no viewport shows still plays back the characters around it (#713): its tick moves them, so the bump and
    /// anything else that reads their positions sees them where they are.
    /// </summary>
    public sealed class SessionRemoteMotionTests
    {
        [Fact]
        public void SessionTick_WithNoViewport_MovesRemoteCharacters_NotTheLocalPlayer()
        {
            var net = new SessionNetworkManager("127.0.0.1", 54001) { CurrentState = SessionState.ActiveInWorld };
            var session = new CharacterSession("Akaden", 1, "acc", net);
            session.LocalPlayer.ServerId = 1;
            var self = new PlayerEntity(1, 1) { Position = Vector3.Zero, IsSpawned = true };
            var monster = new WorldEntity(100, 100, EntityType.Monster) { Position = Vector3.Zero, IsSpawned = true, Hpp = 100 };
            session.World.UpsertEntity(self);
            session.World.UpsertEntity(monster);
            var warp = new Vector3(20f, 0f, 0f);
            monster.TargetPosition = warp;
            monster.SnapToTargetPending = true;

            session.Update(TimeSpan.FromMilliseconds(16));

            Assert.Equal(warp, monster.Position);
            Assert.Contains(monster, session.World.GetEntitiesInRadius(warp, 5f));
            Assert.Equal(Vector3.Zero, self.Position);
        }
    }
}
