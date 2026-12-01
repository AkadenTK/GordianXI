// tests/Gordian.Engine.Tests/World/SessionRemoteMotionTests.cs
using System;
using System.Numerics;
using Gordian.Core.World;
using Gordian.Engine.Input;
using Gordian.Engine.Tests.Input;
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
            using var session = ControllerFollowupTests.Session(new InputProfileHub(InputProfile.CreateCompact()));
            session.World.TryGetByServerId(1, out var self);
            var monster = new WorldEntity(100, 100, EntityType.Monster) { Position = Vector3.Zero, IsSpawned = true, Hpp = 100 };
            session.World.UpsertEntity(monster);
            var warp = new Vector3(20f, 0f, 0f);
            monster.TargetPosition = warp;
            monster.SnapToTargetPending = true;

            session.Update(TimeSpan.FromMilliseconds(16));

            Assert.Equal(warp, monster.Position);
            Assert.Contains(monster, session.World.GetEntitiesInRadius(warp, 5f));
            Assert.Equal(Vector3.Zero, self!.Position);
        }
    }
}
