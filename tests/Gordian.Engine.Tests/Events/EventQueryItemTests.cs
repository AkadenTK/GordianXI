// tests/Gordian.Engine.Tests/Events/EventQueryItemTests.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Tables;
using Gordian.Core.Resources.Ui;
using Gordian.Core.World;
using Gordian.Engine.Events;
using Gordian.Engine.Tests.Resources;
using Gordian.Engine.Ui;
using Gordian.Tests.Shared;
using Xunit;

namespace Gordian.Engine.Tests.Events
{
    /// <summary>
    /// An event's query through the controller (#1033, #1035): a row that names an item keeps its item and its colour run,
    /// and opcode 0xB4 sub 6 answers the open query with the option under the cursor.
    /// </summary>
    public class EventQueryItemTests
    {
        private static readonly TimeSpan Frame = TimeSpan.FromSeconds(1.0 / 60);
        private const uint Actor = 0x010F0061;

        private static byte[] Ref(int index) => new[] { (byte)(0x8000 | index), (byte)((0x8000 | index) >> 8) };

        [Fact]
        public void ItemRow_KeepsItsItemAndRun_AndTheEventPressesTheQuery()
        {
            // 24 msg 0 (default 0, hidden 0) ; 1C 30 frames ; B4 06 00 (press) ; 25 (wait) ; 21.
            var code = new byte[] { 0x24 }.Concat(Ref(0)).Concat(Ref(0)).Concat(Ref(0)).Concat(new byte[] { 0x1C }).Concat(Ref(1))
                .Concat(new byte[] { 0xB4, 0x06, 0x00, 0x25, 0x21 }).ToArray();
            var script = EventDatBuilder.Build((Actor, new ushort[] { 155 }, new ushort[] { 0 }, new uint[] { 0, 30 }, code));
            // "Take?" 0B 7F 80 01 {01 05 23 p0} "." 07 "None."
            var message = Encoding.ASCII.GetBytes("Take?").Concat(new byte[] { 0x0B, 0x7F, 0x80, 0x01, 0x01, 0x05, (byte)'#', 0x82, 0x80, 0x80, 0x80 })
                .Concat(Encoding.ASCII.GetBytes(".")).Concat(new byte[] { 0x07 }).Concat(Encoding.ASCII.GetBytes("None.")).ToArray();
            var dialog = ZoneDialogTableTests.BuildDialogDat(message);
            var parser = new Gordian.Core.Network.PacketParser(new Gordian.Core.Config.SessionProfile(), (_, _) => System.Threading.Tasks.Task.CompletedTask);
            var controller = new EventDialogController(id => id == ZoneEventScript.GetFileId(0) ? script : id == ZoneDialogTable.GetFileId(0) ? dialog : null);
            var query = new UiMenuDefinition
            {
                Name = StockUiMenuController.QueryMenu,
                Frame = new UiMenuFrame { X = 16, Y = 208, Width = 366, Height = 88 },
                Buttons = new List<UiMenuButton>
                {
                    new() { ButtonId = 1, X = 28, Y = 28, Width = 132, Height = 16, NavUp = 1, NavDown = 2, NavLeft = 1, NavRight = 1 },
                    new() { ButtonId = 2, X = 28, Y = 48, Width = 132, Height = 16, NavUp = 1, NavDown = 2, NavLeft = 2, NavRight = 2 },
                },
            };
            var menus = new StockUiMenuController { Library = UiResourceLibrary.FromDefinitions(new[] { query }) };
            controller.Attach(parser.Progression, parser.ProgressionModule, parser.World, parser.LocalPlayer, new StockUiChat(), menus, () => "Ledger");
            parser.World.UpsertEntity(new WorldEntity(Actor, (ushort)(Actor & 0x3FF), EntityType.Npc));

            parser.Progression.StartEvent(Actor, 0x61, 0, 155, 0, numericParams: new[] { 4181 });
            for (int i = 0; i < 10 && !(menus.Top?.IsQuery ?? false); i++) controller.Tick(Frame);
            var open = Assert.IsType<StockUiOpenMenu>(menus.Top);
            Assert.True(open.IsQuery);
            var row = open.QueryOptions[0];
            Assert.Equal((ushort)4181, row.ItemId);
            Assert.Equal(4181, open.DescribedItem);
            var run = Assert.Single(row.Runs!, r => r.Category == ChatLogRunCategory.Item);
            Assert.Equal(0, run.Start);
            Assert.Equal((ushort)0, open.QueryOptions[1].ItemId);

            // The wait runs out, B4 06 00 answers with the cursor's option (the first), and the event goes on to its end.
            for (int i = 0; i < 90 && controller.IsActive; i++) controller.Tick(Frame);
            Assert.False(menus.IsOpen);
            Assert.False(controller.IsActive);
        }
    }
}
