// tests/Gordian.App.Tests/Graphics/StockUiTreasureWindowTests.cs
using System;
using System.Buffers.Binary;
using System.Text;
using System.Threading.Tasks;
using Gordian.App.Graphics;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Ui;
using Gordian.Core.World;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>The Treasure Pool window (#143) rendered from the retail DATs on D3D11 (GORDIAN_UI_DUMP writes the frame).</summary>
    public class StockUiTreasureWindowTests
    {
        [Fact]
        public void TreasureWindowsKeepTheirOwnGradient_OthersStayOpaque()
        {
            var definition = new UiMenuDefinition { Name = StockUiTreasurePool.ListMenu, Frame = new UiMenuFrame { Width = 182, Height = 190 } };
            var list = new StockUiOpenMenu(definition, null, Array.Empty<string>(), null) { IsTreasureList = true };
            var action = new StockUiOpenMenu(definition, list, Array.Empty<string>(), null) { TreasureActionSlot = 0 };
            var done = new StockUiOpenMenu(definition, list, Array.Empty<string>(), null) { IsTreasureDone = true };
            Assert.False(StockUiMenuWindow.HasOpaqueBody(list));
            Assert.False(StockUiMenuWindow.HasOpaqueBody(action));
            Assert.False(StockUiMenuWindow.HasOpaqueBody(done));
            var other = new StockUiOpenMenu(definition, null, Array.Empty<string>(), null);
            Assert.True(StockUiMenuWindow.HasOpaqueBody(other));
            Assert.Null(StockUiMenuWindow.BodyAlpha(other, hideCursor: false));
            foreach (var menu in new[] { list, action, done })
            {
                Assert.Equal(StockUiBodyAlpha.Active, StockUiMenuWindow.BodyAlpha(menu, hideCursor: false));
                Assert.Equal(StockUiBodyAlpha.Inactive, StockUiMenuWindow.BodyAlpha(menu, hideCursor: true));
            }
            // Under Cast Lot / Pass or Done the list shows no pointer and draws fainter (#1542).
            Assert.True(list.HidesPointerUnderChild);
        }

        /// <summary>
        /// The share of the scene behind each row of the list, as read from retail (local LSB, 2026-12-22, #1542): the DAT's
        /// 0x40 -> 0x7F gradient over the frame's 190 px, changed by <see cref="StockUiBodyAlpha"/> and capped at solid.
        /// </summary>
        [Theory]
        [InlineData(true, 7, 0.21)]
        [InlineData(true, 31, 0.13)]
        [InlineData(true, 55, 0.03)]
        [InlineData(true, 67, 0)]
        [InlineData(true, 181, 0)]
        [InlineData(false, 7, 0.58)]
        [InlineData(false, 31, 0.50)]
        [InlineData(false, 55, 0.40)]
        [InlineData(false, 103, 0.20)]
        [InlineData(false, 163, 0)]
        public void ListLetsTheSceneThroughAsRetail(bool active, int y, double share)
        {
            var alpha = active ? StockUiBodyAlpha.Active : StockUiBodyAlpha.Inactive;
            double top = alpha.Apply(UiColor.Neutral with { A = 0x40 }).A, bottom = alpha.Apply(UiColor.Neutral with { A = 0x7F }).A;
            double through = Math.Max(0, 1 - (top + (bottom - top) * y / 190) / 0x80);
            Assert.InRange(through, share - 0.03, share + 0.03);
        }

        private static byte[] TrophyList(byte slot, ushort itemId, uint startTime, byte entry, ushort localLot, string leader, ushort leaderLot)
        {
            var p = new byte[56];
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(0, 4), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(4, 4), 0x01000200);
            BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(12, 2), itemId);
            p[16] = slot;
            p[17] = entry;
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(20, 4), startTime);
            BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(24, 2), (ushort)(localLot > 0 ? 1 : 0));
            BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(26, 2), localLot);
            BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(34, 2), leaderLot);
            Encoding.ASCII.GetBytes(leader).CopyTo(p.AsSpan(36));
            return p;
        }

        [Fact]
        public void RendersPoolListWithCountdownInfoAndLotWindow()
        {
            using var screen = StockUiOffscreen.TryCreate();
            if (screen == null) return;

            var pool = new TreasurePoolState();
            var dispatcher = new PacketDispatcher();
            new TreasurePacketModule(pool, new LocalPlayerState { ServerId = 1 }, null, (_, _) => Task.CompletedTask).Register(dispatcher);
            // A crystal found just now, a cloth a minute ago (lotted 337, Gemini leads with 512), a passed beastcoin.
            uint now = 600_000;
            dispatcher.Dispatch(new PacketHeader(0x0D2, 60, 1), TrophyList(0, 4096, now - 3_000, 0, 0, "", 0));
            dispatcher.Dispatch(new PacketHeader(0x0D2, 60, 1), TrophyList(1, 816, now - 63_000, (byte)TreasureEntryKind.Lot, 337, "Gemini", 512));
            dispatcher.Dispatch(new PacketHeader(0x0D2, 60, 1), TrophyList(2, 880, now - 120_000, (byte)TreasureEntryKind.Pass, 0, "", 0));

            var menus = new StockUiMenuController
            {
                Library = screen.Library,
                TreasurePool = pool,
                ItemLookup = id => screen.Resources.TryGetItem(id, out var record) ? record : null,
            };
            var list = menus.OpenTreasurePool(null)!;
            menus.Move(Gordian.Engine.Input.InputAction.MenuDown); // the cloth
            Assert.Equal(816, list.DescribedItem); // the shared item info window describes the row (#418)
            Assert.NotNull(list.ShownDescriptionPage);
            menus.Activate(); // Cast Lot / Pass
            Assert.Equal(2, menus.OpenMenus.Count);

            StockUiPlacement Place(StockUiOpenMenu menu)
            {
                var frame = menu.Menu.Frame;
                return StockUiLayout.Place(frame.Anchor, frame.X, frame.Y, frame.Width, frame.Height, 1, screen.Width, screen.Height);
            }
            float window1Top = screen.Height - 150;
            var layout = new StockUiScreen(screen.Width, screen.Height, window1Top);
            // The party window with the roll column for the selected cloth: we lotted 337, the other member has not acted.
            Assert.True(screen.Library.TryGetMenu("ptw2", out var party));
            var partyAt = StockUiLayout.Place(party.Frame.Anchor, party.Frame.X, party.Frame.Y, party.Frame.Width, party.Frame.Height, 1, screen.Width, screen.Height);
            var rolls = new[] { StockUiTreasurePool.RollText(pool.GetMemberEntry(1, 1, 1)), StockUiTreasurePool.RollText(pool.GetMemberEntry(1, 2, 1)) };
            Assert.Equal(new[] { "337", "?" }, rolls);
            var shot = screen.Render(r =>
            {
                foreach (var menu in menus.OpenMenus)
                {
                    StockUiMenuWindow.Draw(r, screen.Library, screen.Font, menu, Place(menu), 0, logFont: screen.LogFont, screen: layout,
                        treasureActionOpen: menu.IsTreasureList, hideCursor: menu.IsTreasureList);
                }
                r.DrawMenu(party, partyAt, includeButtons: false);
                StockUiTreasureWindow.DrawChest(r, screen.Font, partyAt);
                StockUiTreasureWindow.DrawRollColumn(r, screen.Font, party, partyAt, rolls, label: true);
            }, "gpu_treasure_pool.png");

            var at = Place(list);
            int px = (int)at.X, py = (int)at.Y;
            // Row names after the icon boxes; no countdowns while Cast Lot / Pass is open over the list (#1080).
            Assert.True(screen.HasLightPixel(shot, px + 22, px + 120, py + 5 + 8), "no name on the first row");
            Assert.False(screen.HasLightPixel(shot, px + 140, px + 176, py + 5 + 8), "a countdown under Cast Lot / Pass");
            // With Cast Lot / Pass closed the countdowns show at the rows' right.
            var listOnly = screen.Render(r => StockUiMenuWindow.Draw(r, screen.Library, screen.Font, list, at, 0, logFont: screen.LogFont, screen: layout));
            Assert.True(screen.HasLightPixel(listOnly, px + 140, px + 176, py + 5 + 8), "no countdown on the first row");
            // With the cursor the list is solid low down; under Cast Lot / Pass the green clear colour still shows (#1542).
            Assert.True(screen.Pixel(shot, px + 100, py + 80).G > screen.Pixel(listOnly, px + 100, py + 80).G, "the list is as solid under Cast Lot / Pass");
            // The cloth was lotted: its name is orange-red, not white.
            bool lotted = false;
            for (int x = px + 22; x < px + 120 && !lotted; x++)
            {
                var p = screen.Pixel(shot, x, py + 23 + 8);
                lotted = p.R > 200 && p.G > 90 && p.G < 190 && p.B < 140;
            }
            Assert.True(lotted, "the lotted row is not orange-red");
            // The description alone sits on Window 1's top edge: the name line and a description line.
            Assert.True(screen.HasLightPixel(shot, px + 48, px + 300, (int)window1Top - 56 + 4 + 8), "no item name above the log");
            // The roll column left of the party window: light digits in the first member's box.
            var firstRow = party.Buttons[0];
            Assert.True(screen.HasLightPixel(shot, (int)partyAt.X - 27, (int)partyAt.X - 1, (int)partyAt.Y + firstRow.Y + 6, 170), "no lot beside the party row");
            // The Cast Lot / Pass window over the list's right part, level with the cloth's row (#1080).
            var lot = Place(menus.Top!);
            Assert.Equal((px + 134, py + 23), ((int)lot.X, (int)lot.Y));
            // The cursor is on Cast Lot, greyed after a lot (#1541), so Pass is not drawn in the selected orange.
            bool orange = false;
            for (int x = (int)lot.X + 21; x < (int)lot.X + 100 && !orange; x++)
            {
                var p = screen.Pixel(shot, x, (int)lot.Y + 21 + 7);
                orange = p.R > 200 && p.G > 120 && p.B < 120;
            }
            Assert.Equal(StockUiTreasurePool.LotButton, menus.Top!.SelectedButtonId);
            Assert.False(orange, "Pass drawn as selected");
        }
    }
}
