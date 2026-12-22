// tests/Gordian.Engine.Tests/Events/EventHudTests.cs
using System;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources.Events;
using Gordian.Core.World;
using Gordian.Engine.Events;
using Gordian.Engine.Sessions;
using Gordian.Tests.Shared;
using Xunit;

namespace Gordian.Engine.Tests.Events
{
    /// <summary>The tests that point the static <see cref="EventDialogController.DatLoader"/> at a script run alone.</summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class StaticEventLoaderCollection
    {
        public const string Name = "Static event DAT loader";
    }

    /// <summary>What an event takes from the HUD and the target: the status icons (#1490) and the target at its end (#1487).</summary>
    [Collection(StaticEventLoaderCollection.Name)]
    public class EventHudTests
    {
        private static readonly TimeSpan Frame = TimeSpan.FromSeconds(1.0 / 60);
        private const uint Npc = 0x010F0061;
        private const uint Bystander = 0x010F0062;

        // 38 [first] ; 1C 5 (wait 5 frames) ; 38 [second] ; 1C 5 ; 21 (end)
        private static byte[] MaskScript(uint first, uint second) => EventDatBuilder.Build((Npc, new ushort[] { 155 }, new ushort[] { 0 },
            new uint[] { first, second, 5 },
            new byte[] { 0x38, 0x00, 0x80, 0x1C, 0x02, 0x80, 0x38, 0x01, 0x80, 0x1C, 0x02, 0x80, 0x21 }));

        private static (EventDialogController Controller, PacketParser Parser) Start(byte[] script, CutsceneFlags serverFlags)
        {
            var parser = new PacketParser(new Gordian.Core.Config.SessionProfile(), (_, _) => System.Threading.Tasks.Task.CompletedTask);
            var controller = new EventDialogController(id => id == ZoneEventScript.GetFileId(0) ? script : null);
            controller.Attach(parser.Progression, parser.ProgressionModule, parser.World, parser.LocalPlayer, new Gordian.Engine.Ui.StockUiChat(),
                new Gordian.Engine.Ui.StockUiMenuController(), () => "Akaden");
            parser.World.UpsertEntity(new WorldEntity(Npc, (ushort)(Npc & 0x3FF), EntityType.Npc));
            parser.Progression.StartEvent(Npc, 0x60, 0, 155, (ushort)serverFlags);
            return (controller, parser);
        }

        [Theory]
        [InlineData(0x13u, 0x01u)] // Port Jeuno's event 432
        [InlineData(0x1Bu, 0x00u)] // Bastok Mines' event 602
        public void StatusIcons_StayHiddenUntilTheEnd_OnceTheMaskSetsNoPcs(uint first, uint second)
        {
            var (controller, _) = Start(MaskScript(first, second), CutsceneFlags.None);
            controller.Tick(Frame); // the event begins; its script runs from the next frame
            Assert.True(controller.IsActive);
            Assert.False(controller.HidesStatusIcons);

            controller.Tick(Frame);
            Assert.True(controller.HidesStatusIcons);
            for (int i = 0; i < 7; i++) controller.Tick(Frame); // the second mask has dropped the bit
            Assert.True(controller.IsActive);
            Assert.True(controller.HidesStatusIcons);

            for (int i = 0; i < 60 && controller.IsActive; i++) controller.Tick(Frame);
            Assert.False(controller.IsActive);
            Assert.False(controller.HidesStatusIcons);
        }

        [Theory]
        [InlineData(0x08u, CutsceneFlags.None)]
        [InlineData(0x01u, CutsceneFlags.None)]
        [InlineData(0x00u, CutsceneFlags.NoPcs)] // the server's flag alone
        public void StatusIcons_Stay_WithoutTheScriptsNoPcs(uint mask, CutsceneFlags serverFlags)
        {
            var (controller, _) = Start(MaskScript(mask, mask), serverFlags);
            for (int i = 0; i < 60; i++)
            {
                controller.Tick(Frame);
                if (i == 0) Assert.True(controller.IsActive);
                Assert.False(controller.HidesStatusIcons);
            }
        }

        [Fact]
        public void TheTarget_IsDroppedByTheServersRelease_WithoutAnEvent()
        {
            using var session = new CharacterSession("Tester", 1, "acct", new SessionNetworkManager("127.0.0.1", 54231));
            session.World.UpsertEntity(new WorldEntity(Npc, (ushort)(Npc & 0x3FF), EntityType.Npc));
            session.ActionService.SetTargetByServerId(Npc);
            var dispatcher = (PacketDispatcher)session.NetworkManager.Parser.Dispatcher;
            void Release(EventUcOffMode mode) => dispatcher.Dispatch(new PacketHeader(S2C_0x052_EventUcOff.PacketId, 8, 1), new byte[] { (byte)mode, 0, 0, 0 });

            Release(EventUcOffMode.EventRecvPending); // answers an event update; not the end of the talk
            Assert.Equal(Npc, session.ActionService.CurrentTarget?.ServerId);
            Release(EventUcOffMode.Standard);
            Assert.Null(session.ActionService.CurrentTarget);
        }

        [Fact]
        public void TheOpenMenus_CloseWhenTheServerStartsAnEvent()
        {
            // Retail on local LSB, 2026-12-21 (#1488).
            using var session = new CharacterSession("Tester", 1, "acct", new SessionNetworkManager("127.0.0.1", 54231));
            var menus = session.ActionService.Menus;
            menus.Library = Gordian.Core.Resources.Ui.UiResourceLibrary.FromDefinitions(new[]
            {
                new Gordian.Core.Resources.Ui.UiMenuDefinition { Name = Gordian.Engine.Ui.StockUiMenuEntries.MainMenu, Buttons = new[] { new Gordian.Core.Resources.Ui.UiMenuButton { ButtonId = 1 } } },
            });
            Assert.True(menus.OpenMainMenu());
            session.NetworkManager.Progression.StartEvent(Npc, 0x61, 0, 155, 0);
            Assert.False(menus.IsOpen);
        }

        [Fact]
        public void TheTarget_IsDropped_WhenTheEventHasNoScript()
        {
            var previous = EventDialogController.DatLoader;
            EventDialogController.DatLoader = _ => null;
            try
            {
                using var session = new CharacterSession("Tester", 1, "acct", new SessionNetworkManager("127.0.0.1", 54231));
                session.World.UpsertEntity(new WorldEntity(Npc, (ushort)(Npc & 0x3FF), EntityType.Npc));
                session.ActionService.SetTargetByServerId(Npc);
                session.NetworkManager.Progression.StartEvent(Npc, 0x61, 0, 155, 0);
                for (int i = 0; i < 4; i++) session.Events.Tick(Frame);
                Assert.False(session.Events.IsActive);
                Assert.Null(session.ActionService.CurrentTarget);
            }
            finally
            {
                EventDialogController.DatLoader = previous;
            }
        }

        [Fact]
        public void TheTarget_IsDropped_WhenTheServerCancelsAnEventThatWaitsForItsNpc()
        {
            var previous = EventDialogController.DatLoader;
            byte[] script = MaskScript(0, 0);
            EventDialogController.DatLoader = id => id == ZoneEventScript.GetFileId(0) ? script : null;
            try
            {
                using var session = new CharacterSession("Tester", 1, "acct", new SessionNetworkManager("127.0.0.1", 54231));
                session.World.UpsertEntity(new WorldEntity(Bystander, (ushort)(Bystander & 0x3FF), EntityType.Npc)); // not the event's NPC
                session.ActionService.SetTargetByServerId(Bystander);
                session.NetworkManager.Progression.StartEvent(Npc, 0x61, 0, 155, 0);
                session.Events.Tick(Frame);
                Assert.False(session.Events.IsActive);
                Assert.Equal(Bystander, session.ActionService.CurrentTarget?.ServerId);

                session.NetworkManager.Progression.CancelEventByServer();
                session.Events.Tick(Frame);
                Assert.Null(session.ActionService.CurrentTarget);
            }
            finally
            {
                EventDialogController.DatLoader = previous;
            }
        }

        [Theory]
        [InlineData(Npc, false)]
        [InlineData(Bystander, false)] // whoever is targeted, not only the one who talks
        [InlineData(Npc, true)]        // released by the server (S2C 0x052)
        public void TheTarget_StaysDuringTheEvent_AndIsDroppedAtItsEnd(uint targeted, bool released)
        {
            var previous = EventDialogController.DatLoader;
            byte[] script = MaskScript(0, 0);
            EventDialogController.DatLoader = id => id == ZoneEventScript.GetFileId(0) ? script : null;
            try
            {
                using var session = new CharacterSession("Tester", 1, "acct", new SessionNetworkManager("127.0.0.1", 54231));
                foreach (uint id in new[] { Npc, Bystander }) session.World.UpsertEntity(new WorldEntity(id, (ushort)(id & 0x3FF), EntityType.Npc));
                session.ActionService.SetTargetByServerId(targeted);
                session.NetworkManager.Progression.StartEvent(Npc, 0x61, 0, 155, 0);
                for (int i = 0; i < 4; i++) session.Events.Tick(Frame);
                Assert.True(session.Events.IsActive);
                Assert.Equal(targeted, session.ActionService.CurrentTarget?.ServerId);

                if (released) session.NetworkManager.Progression.CancelEventByServer();
                for (int i = 0; i < 60 && session.Events.IsActive; i++) session.Events.Tick(Frame);
                Assert.False(session.Events.IsActive);
                Assert.Null(session.ActionService.CurrentTarget);
            }
            finally
            {
                EventDialogController.DatLoader = previous;
            }
        }
    }
}
