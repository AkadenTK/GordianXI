// tests/Gordian.App.Tests/Graphics/StockUiSearchResultsRenderTests.cs
using Gordian.App.Graphics;
using Gordian.Engine.Input;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// The search list rendered from the retail DATs on D3D11 (retail client on local LSB, 2026-12-14): the "Search Results"
    /// bar's text stays near-white with the cursor on it or on a person, never the selection's orange, and its bar is brighter
    /// under the cursor (#1260); the person rows dim off the cursor and warm on it (#1279). GORDIAN_UI_DUMP writes the frames.
    /// </summary>
    public class StockUiSearchResultsRenderTests
    {
        [Fact]
        public void ResultsBar_StaysNearWhite_AndBrightensItsBarUnderTheCursor()
        {
            using var screen = StockUiOffscreen.TryCreate();
            if (screen == null) return;
            var menus = new StockUiMenuController { Library = screen.Library };
            menus.OpenSearchResults(new StockUiPeopleResult(new[] { new StockUiPerson("Gemini", CharacterId: 1), new StockUiPerson("Claude", CharacterId: 2) }));
            var menu = menus.Top!;
            Assert.Equal(StockUiPeoplePurpose.SearchResults, menu.PeoplePurpose);
            menu.SelectedButtonId = 1;

            var frame = menu.Menu.Frame;
            var placement = StockUiLayout.Place(frame.Anchor, frame.X, frame.Y, frame.Width, frame.Height, 1, screen.Width, screen.Height);
            var firstRow = menu.Menu.FindButton(1)!;
            byte[] onBar = screen.Render(r => StockUiMenuWindow.Draw(r, screen.Library, screen.Font, menu, placement, 0, logFont: screen.LogFont),
                "gpu_search_results_bar_selected.png");
            menus.Move(InputAction.MenuDown);
            Assert.Equal(1, menu.EntryIndex(menu.SelectedButtonId));
            byte[] offBar = screen.Render(r => StockUiMenuWindow.Draw(r, screen.Library, screen.Font, menu, placement, 0, logFont: screen.LogFont),
                "gpu_search_results_bar_idle.png");

            // "Search Results" spans about x 9-140 of the row; orange is red well above blue, near-white has blue close to red.
            (int White, int Orange) Glyphs(byte[] rgba)
            {
                int white = 0, orange = 0;
                for (int y = 0; y < firstRow.Height; y++)
                    for (int x = 9; x < 140; x++)
                    {
                        var (r, g, b) = screen.Pixel(rgba, (int)(placement.X + firstRow.X + x), (int)(placement.Y + firstRow.Y + y));
                        if (r > 200 && b > 190) white++;
                        if (r > 200 && r - b > 90) orange++;
                    }
                return (white, orange);
            }
            foreach (var (rgba, state) in new[] { (onBar, "under the cursor"), (offBar, "with the cursor on a person") })
            {
                var (white, orange) = Glyphs(rgba);
                Assert.True(white > 20, $"no near-white text on the bar {state} ({white} px)");
                Assert.True(orange < 5, $"orange text on the bar {state} ({orange} px)");
            }

            // Between "[2]" and the triangle (x 210 of the row) the bar alone shows: red under the cursor, grey-lavender otherwise.
            var lit = screen.Pixel(onBar, (int)(placement.X + firstRow.X + 210), (int)(placement.Y + firstRow.Y + firstRow.Height / 2));
            var idle = screen.Pixel(offBar, (int)(placement.X + firstRow.X + 210), (int)(placement.Y + firstRow.Y + firstRow.Height / 2));
            Assert.True(lit.R > idle.R + 40, $"the bar under the cursor should be redder than the idle one ({lit} vs {idle})");
            Assert.True(idle.B > idle.R, $"the idle bar should lean lavender ({idle})");
        }

        /// <summary>
        /// A person row (#1279, retail client on local LSB, 2026-12-14): its name a dim grey-white off the cursor, peaking
        /// near (201, 201, 207), a warm off-white on the cursor's row, near (255, 242, 219); a party member's pale cyan, white
        /// on the cursor; the nation's emblem added dimly, never its full white rim; the cursor's red bar from the frame's left edge.
        /// </summary>
        [Fact]
        public void PersonRows_DimOffTheCursor_WarmOnIt()
        {
            using var screen = StockUiOffscreen.TryCreate();
            if (screen == null) return;
            var menus = new StockUiMenuController { Library = screen.Library };
            var plain = new StockUiPerson("Gemini", CharacterId: 1) { Jobs = "[RDM99/NIN49]Hum", MissionRank = 1, Nation = 1 };
            var member = new StockUiPerson("Claude", CharacterId: 2) { Jobs = "[DRG99/SAM49]Mit", Standing = StockUiPersonStanding.PartyMember };
            menus.OpenSearchResults(new StockUiPeopleResult(new[] { plain, member }));
            var menu = menus.Top!;
            menu.SelectedButtonId = 1;
            var frame = menu.Menu.Frame;
            var placement = StockUiLayout.Place(frame.Anchor, frame.X, frame.Y, frame.Width, frame.Height, 1, screen.Width, screen.Height);
            var firstRow = menu.Menu.FindButton(1)!;
            byte[] Render(string name) => screen.Render(r => StockUiMenuWindow.Draw(r, screen.Library, screen.Font, menu, placement, 0, logFont: screen.LogFont), name);
            byte[] onBar = Render("gpu_search_rows_off_cursor.png");
            menus.Move(InputAction.MenuDown);
            byte[] onPlain = Render("gpu_search_rows_cursor_on_person.png");
            menus.Move(InputAction.MenuDown);
            byte[] onMember = Render("gpu_search_rows_cursor_on_member.png");

            // Row r (0 the bar, 1 Gemini, 2 Claude): the brightest pixel in frame columns x0..x1.
            (int R, int G, int B) Peak(byte[] rgba, int row, int x0, int x1)
            {
                (int R, int G, int B) best = (0, 0, 0);
                int top = (int)(placement.Y + firstRow.Y) + row * firstRow.Height;
                for (int y = top; y < top + firstRow.Height; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        var (r, g, b) = screen.Pixel(rgba, (int)(placement.X + firstRow.X) + x, y);
                        if (r + g + b > best.R + best.G + best.B) best = (r, g, b);
                    }
                return best;
            }
            int nameX = (int)StockUiPeopleWindow.NameX, nameEnd = nameX + 60;
            var off = Peak(onBar, 1, nameX, nameEnd);
            Assert.InRange(off.R, 185, 215);
            Assert.InRange(off.B - off.R, -5, 15);
            var on = Peak(onPlain, 1, nameX, nameEnd);
            Assert.True(on.R > 240 && on.R - on.B > 20, $"the cursor's name should be a warm off-white ({on})");
            var cyan = Peak(onBar, 2, nameX, nameEnd);
            Assert.True(cyan.G > 235 && cyan.G - cyan.R > 40, $"a party member off the cursor should be pale cyan ({cyan})");
            var white = Peak(onMember, 2, nameX, nameEnd);
            Assert.True(white.R > 235 && white.B > 235, $"a party member on the cursor should be white ({white})");

            // The emblem (15 px at x 132): added at about 0.37, so even its white rim stays dim. Its left half only: the rank's
            // digit stands at its right edge.
            var emblem = Peak(onBar, 1, (int)StockUiPeopleWindow.RankBoxX, (int)StockUiPeopleWindow.RankBoxX + 7);
            Assert.True(emblem.R + emblem.G + emblem.B < 3 * 170, $"the emblem should be dim ({emblem})");

            // The cursor's bar covers the frame's first columns (ours used to start 8 px in).
            var edge = screen.Pixel(onPlain, (int)placement.X + 2, (int)(placement.Y + firstRow.Y) + firstRow.Height + firstRow.Height / 2);
            var idleEdge = screen.Pixel(onBar, (int)placement.X + 2, (int)(placement.Y + firstRow.Y) + firstRow.Height + firstRow.Height / 2);
            Assert.True(edge.R > idleEdge.R + 25, $"the cursor's bar should reach the frame's left edge ({edge} vs {idleEdge})");
        }
    }
}
