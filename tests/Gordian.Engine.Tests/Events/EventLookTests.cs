// tests/Gordian.Engine.Tests/Events/EventLookTests.cs
using Gordian.Core.World;
using Gordian.Engine.Events;
using Xunit;

namespace Gordian.Engine.Tests.Events
{
    /// <summary>The look the event VM gives an entity (0x1E / 0x4A / 0x79, 0x7B) as the controller stores it (#555).</summary>
    public class EventLookTests
    {
        private static (EventDialogController Controller, Gordian.Core.Network.PacketParser Parser) Attached()
        {
            var parser = new Gordian.Core.Network.PacketParser(new Gordian.Core.Config.SessionProfile(), (_, _) => System.Threading.Tasks.Task.CompletedTask);
            var controller = new EventDialogController();
            controller.Attach(parser.Progression, parser.ProgressionModule, parser.World, parser.LocalPlayer, new Gordian.Engine.Ui.StockUiChat(),
                new Gordian.Engine.Ui.StockUiMenuController(), () => "Midras");
            return (controller, parser);
        }

        /// <summary>
        /// An entity may look at itself, at a point on its own skeleton: four of the nine retail looks with speech frame 10
        /// do (Midras in Western Adoulin event 5087, the player in Northern San d'Oria event 37). 0x7B ends the look.
        /// </summary>
        [Fact]
        public void SelfLook_KeepsItsSpeechFrame_UntilCleared()
        {
            var (controller, parser) = Attached();
            parser.World.UpsertEntity(new WorldEntity(0x011003A1, 0x3A1, EntityType.Npc));
            parser.World.UpsertEntity(new WorldEntity(0x011003A2, 0x3A2, EntityType.Npc));
            var host = (IEventVmHost)controller;
            Assert.True(parser.World.TryGetByServerId(0x011003A1, out var midras));

            host.SetEntityLook(0x011003A1, 0x011003A1, 10);
            Assert.Equal(new EventLook(0x011003A1, 10), midras.EventLook);

            host.SetEntityLook(0x011003A1, 0x011003A2, 6);
            Assert.Equal(new EventLook(0x011003A2, 6), midras.EventLook);

            host.SetEntityLook(0x011003A1, uint.MaxValue, -1);
            Assert.Null(midras.EventLook);
        }
    }
}
