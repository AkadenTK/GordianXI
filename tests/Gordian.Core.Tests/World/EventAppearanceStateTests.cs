// tests/Gordian.Core.Tests/World/EventAppearanceStateTests.cs
using Gordian.Core.Resources.Models;
using Gordian.Core.World;
using Xunit;

namespace Gordian.Core.Tests.World
{
    /// <summary>The look and size a running event gives an entity in place of the server's (opcode 0xB6, #704).</summary>
    public class EventAppearanceStateTests
    {
        [Fact]
        public void DrawnAppearance_IsTheEventsWhileSet_ThenTheServers()
        {
            var npc = new WorldEntity(0x010F7060, 0x60, EntityType.Npc);
            Assert.Same(npc.Appearance, npc.DrawnAppearance);

            var dressed = npc.Appearance.Copy();
            dressed.GrapIdTable[0] = 0x030F;
            npc.EventAppearance = dressed;
            Assert.Same(dressed, npc.DrawnAppearance);
            Assert.Equal(0, npc.Appearance.FaceModel); // the copy has its own grap table

            npc.EventAppearance = null;
            Assert.Same(npc.Appearance, npc.DrawnAppearance);
        }

        [Fact]
        public void EventModelScale_ReplacesTheBuildScale()
        {
            var player = new PlayerEntity(0x01000002, 0x401) { GraphSize = 2 };
            var hume = new ModelBody(0.4f, new[] { 0.95f, 1f, 1.05f, 1f }, IsCharacter: true);
            Assert.Equal(1.05f, EntityDrawScale.Of(player, hume));
            player.EventModelScale = 0.95f;
            Assert.Equal(0.95f, EntityDrawScale.Of(player, hume));
            Assert.Equal(0.95f, EntityDrawScale.Of(player));
            player.EventModelScale = 0;
            Assert.Equal(1.05f, EntityDrawScale.Of(player, hume));
        }
    }
}
