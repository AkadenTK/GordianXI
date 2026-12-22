// tests/Gordian.App.Tests/Graphics/StockUiSynthesisWindowRenderTests.cs
using System;
using System.Collections.Generic;
using System.Linq;
using Gordian.App.Graphics;
using Gordian.Core.Network.Packets;
using Gordian.Engine.Ui;
using Gordian.Core.World;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>Offscreen D3D11 render of the synthesis grid (#330) on the retail DAT frames (GORDIAN_UI_DUMP writes gpu_synthesis_grid.png).</summary>
    public class StockUiSynthesisWindowRenderTests
    {
        [Fact]
        public void RendersTheGridWithTheCrystalWordSlotIconsCountAndTheInventoryBeside()
        {
            using var screen = StockUiOffscreen.TryCreate();
            if (screen == null) return;

            var inventory = new InventoryState();
            inventory.SetContainerSizes(ContainerId.Inventory, 30, 30);
            inventory.SetItem(ContainerId.Inventory, 1, 4096, 9, ItemLockFlag.Normal);   // Fire Crystal x9
            inventory.SetItem(ContainerId.Inventory, 2, 642, 9, ItemLockFlag.Normal);    // Zinc Ore x9
            inventory.SetItem(ContainerId.Inventory, 3, 1193, 12, ItemLockFlag.Normal);  // H.Q. Crab Shell x12
            var menus = new StockUiMenuController
            {
                Library = screen.Library,
                Inventory = inventory,
                ItemLookup = id => screen.Resources.TryGetItem(id, out var record) ? record : null,
            };
            var crystal = new StockUiItemRow(4096, "Fire Crystal", 9, ContainerId.Inventory, 1, 12);
            var grid = menus.OpenSynthesisGrid(null, crystal);
            Assert.NotNull(grid);
            grid!.SynthesisSlots[0] = new StockUiSynthesisSlot(642, 3, 2);
            grid.SelectedButtonId = 2; // an empty slot: the empty description window
            var frame = grid.Menu.Frame;
            var placement = StockUiLayout.Place(frame.Anchor, frame.X, frame.Y, frame.Width, frame.Height, 1, screen.Width, screen.Height);
            int gx = (int)placement.X, gy = (int)placement.Y;
            var layout = new StockUiScreen(screen.Width, screen.Height, null);
            byte[] pixels = screen.Render(r => StockUiMenuWindow.Draw(r, screen.Library, screen.Font, grid, placement, 0, logFont: screen.LogFont, screen: layout), "gpu_synthesis_grid.png");

            // "Heat" after the crystal's icon in the top band.
            Assert.True(screen.HasLightPixel(pixels, gx + 37, gx + 80, gy + 9), "no element word");
            // Slot 1 (7,22) holds the ore's icon; slot 6 (41,56) is the empty slot art.
            var icon = screen.Pixel(pixels, gx + 7 + 16, gy + 22 + 16);
            var empty = screen.Pixel(pixels, gx + 41 + 16, gy + 56 + 16);
            Assert.True(Math.Abs(icon.R - empty.R) + Math.Abs(icon.G - empty.G) + Math.Abs(icon.B - empty.B) > 30, $"no icon in slot 1: {icon} vs {empty}");
            // The "3" over the icon's bottom right.
            Assert.True(screen.HasLightPixel(pixels, gx + 7 + 24, gx + 7 + 32, gy + 22 + 28), "no count in slot 1");
            // The inventory beside the grid at x 198: the second row's name (the first, the crystal in use, is greyed).
            Assert.True(screen.HasLightPixel(pixels, gx + 182 + 24, gx + 182 + 120, gy + 24 + 8), "no inventory beside the grid");
            Assert.Equal(3, grid.CompanionRows.Count);
            Assert.True(grid.CompanionRows.First().Greyed); // the crystal in use
        }

        [Fact]
        public void AMissingIngredientHasARedX_AndAGreyedOkIsDarker()
        {
            using var screen = StockUiOffscreen.TryCreate();
            if (screen == null) return;

            var menus = Menus(screen, CrystalStacks());
            var grid = menus.OpenSynthesisGrid(null, new StockUiItemRow(4096, "Fire Crystal", 9, ContainerId.Inventory, 1, 12));
            Assert.NotNull(grid);
            grid!.SynthesisSlots[0] = new StockUiSynthesisSlot(642, 1, 2);
            grid.SynthesisSlots[1] = new StockUiSynthesisSlot(642, 1, 0); // not in the inventory
            grid.SelectedButtonId = 3;
            var (px, py, draw) = Drawing(screen, grid);
            byte[] bright = draw("gpu_synthesis_missing.png");
            grid.SetGreyed(new HashSet<int> { StockUiSynthesis.OkButton });
            byte[] dark = draw("gpu_synthesis_greyed_ok.png");

            // The X's core covers x 21-28, y 21-28 of the slot; slots are 34 px apart from (7,22).
            Assert.False(HasRedPixel(screen, bright, px + 7 + 21, py + 22 + 21, 8), "a red X on the held item");
            Assert.True(HasRedPixel(screen, bright, px + 41 + 21, py + 22 + 21, 8), "no red X on the missing item");
            var ok = grid.Menu.FindButton(StockUiSynthesis.OkButton)!;
            int before = PeakBrightness(screen, bright, px + ok.X, py + ok.Y, 32, 32), after = PeakBrightness(screen, dark, px + ok.X, py + ok.Y, 32, 32);
            Assert.True(after < before - 60, $"OK is not darkened: peak {after} vs {before}");
        }

        [Fact]
        public void APricedCrystalStaysGreyUnderTheCursor()
        {
            using var screen = StockUiOffscreen.TryCreate();
            if (screen == null) return;

            int plain = CursorRowPeak(0), priced = CursorRowPeak(500);
            Assert.True(priced < plain - 60, $"the priced row under the cursor is not grey: peak {priced} vs {plain}");

            int CursorRowPeak(uint price)
            {
                var inventory = CrystalStacks();
                inventory.SetItemAttributes(ContainerId.Inventory, 1, 4096, 9, price, ItemLockFlag.Normal, ReadOnlySpan<byte>.Empty);
                var list = Menus(screen, inventory).OpenCrystalList(null);
                Assert.NotNull(list);
                Assert.Equal(price > 0, list!.ItemRows[0].Greyed);
                var (px, py, draw) = Drawing(screen, list);
                // The first row's name, right of its icon.
                return PeakBrightness(screen, draw($"gpu_crystal_row_{price}.png"), px + 28, py + 6, 70, 16);
            }
        }

        private static InventoryState CrystalStacks()
        {
            var inventory = new InventoryState();
            inventory.SetContainerSizes(ContainerId.Inventory, 30, 30);
            inventory.SetItem(ContainerId.Inventory, 1, 4096, 9, ItemLockFlag.Normal); // Fire Crystal x9
            inventory.SetItem(ContainerId.Inventory, 2, 642, 9, ItemLockFlag.Normal);  // Zinc Ore x9
            return inventory;
        }

        private static StockUiMenuController Menus(StockUiOffscreen screen, InventoryState inventory) => new()
        {
            Library = screen.Library,
            Inventory = inventory,
            ItemLookup = id => screen.Resources.TryGetItem(id, out var record) ? record : null,
        };

        private static (int X, int Y, Func<string, byte[]> Draw) Drawing(StockUiOffscreen screen, StockUiOpenMenu menu)
        {
            var frame = menu.Menu.Frame;
            var placement = StockUiLayout.Place(frame.Anchor, frame.X, frame.Y, frame.Width, frame.Height, 1, screen.Width, screen.Height);
            var layout = new StockUiScreen(screen.Width, screen.Height, null);
            return ((int)placement.X, (int)placement.Y, dump => screen.Render(
                r => StockUiMenuWindow.Draw(r, screen.Library, screen.Font, menu, placement, 0, logFont: screen.LogFont, screen: layout), dump));
        }

        private static bool HasRedPixel(StockUiOffscreen screen, byte[] pixels, int x0, int y0, int size)
        {
            for (int y = y0; y < y0 + size; y++)
            {
                for (int x = x0; x < x0 + size; x++)
                {
                    var p = screen.Pixel(pixels, x, y);
                    if (p.R > 180 && p.G < 80 && p.B < 80) return true;
                }
            }
            return false;
        }

        /// <summary>The brightest pixel (its strongest channel) of a rectangle.</summary>
        private static int PeakBrightness(StockUiOffscreen screen, byte[] pixels, int x0, int y0, int width, int height)
        {
            int peak = 0;
            for (int y = y0; y < y0 + height; y++)
            {
                for (int x = x0; x < x0 + width; x++)
                {
                    var p = screen.Pixel(pixels, x, y);
                    peak = Math.Max(peak, Math.Max(p.R, Math.Max(p.G, p.B)));
                }
            }
            return peak;
        }
    }
}
