// tests/Gordian.App.Tests/Graphics/StockUiPartyWindowTests.cs
using Gordian.App.Graphics;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>Party window rows rendered from the retail DATs on D3D11 (GORDIAN_UI_DUMP writes the frames).</summary>
    public class StockUiPartyWindowTests
    {
        /// <summary>
        /// A row at 0 MP draws its MP gauge dimmed into the window, where a row at 1 MP (0 %, no fill either) keeps the bright
        /// empty body (#1079: retail adds about (85, 100, 99) over the window for the bright body, (19, 23, 23) for the dim one).
        /// </summary>
        [Fact]
        public void DimsTheMpGaugeOfAMemberWithNoMp()
        {
            using var screen = StockUiOffscreen.TryCreate(128, 80);
            if (screen == null || !screen.Library.TryGetMenu("ptw2", out var menu)) return;
            var placement = new StockUiPlacement(3, 8, 1, false);
            var shot = screen.Render(r =>
            {
                r.DrawMenu(menu, placement, includeButtons: false);
                StockUiPartyWindow.Draw(r, screen.Font, menu, placement, new[]
                {
                    new PartyRowVitals("Metronome", 1600, 100, 1, 0, 0, IsLeader: true),
                    new PartyRowVitals("Gauge", 2028, 100, 0, 0, 0, IsLeader: false),
                }, showTp: false);
            }, "party_rows_no_mp.png");

            // The MP gauge's body at 3/4 size from the row's (48, 16), left of the MP number.
            int x = (int)placement.X + menu.Buttons[0].X + 56;
            var bright = screen.Pixel(shot, x, (int)placement.Y + menu.Buttons[0].Y + 19);
            var dim = screen.Pixel(shot, x, (int)placement.Y + menu.Buttons[1].Y + 19);
            Assert.True(bright.R + bright.G + bright.B > dim.R + dim.G + dim.B + 150, $"bright {bright}, dim {dim}");
        }

        /// <summary>
        /// An alliance row draws the MP number under the HP gauge's right end, and a member in another zone is the greyed name
        /// alone, with no zone text (#1465).
        /// </summary>
        [Fact]
        public void AllianceRowsShowTheMpNumberAndOnlyTheNameOfAMemberElsewhere()
        {
            using var screen = StockUiOffscreen.TryCreate(128, 112);
            if (screen == null || !screen.Library.TryGetMenu("raid1", out var menu)) return;
            var placement = new StockUiPlacement(3, 4, 1, false);
            var shot = screen.Render(r =>
            {
                r.DrawMenu(menu, placement, includeButtons: false, opaqueBody: true);
                StockUiPartyWindow.DrawAllianceRows(r, screen.Font, menu, placement, new[]
                {
                    new PartyRowVitals("Divider", 1733, 100, 621, 100, 0, IsLeader: false),
                    new PartyRowVitals("Ledger", 0, 0, 0, 0, 0, IsLeader: false, ZoneName: StockUiPartyWindow.ZoneRowText("BastokMine")),
                });
            }, "alliance_rows_mp_and_elsewhere.png");

            int x = (int)placement.X + menu.Buttons[0].X, top = (int)placement.Y;
            bool Light(int fromX, int toX, int fromY, int threshold)
            {
                for (int y = fromY; y < fromY + 10; y++)
                {
                    if (screen.HasLightPixel(shot, fromX, toX, y, threshold)) return true;
                }
                return false;
            }
            int first = top + menu.Buttons[0].Y, second = top + menu.Buttons[1].Y;
            Assert.True(Light(x + 98, x + 104, first + 8, 150));  // the MP number's last digit, past the gauge
            Assert.False(Light(x + 98, x + 104, first + 8, 230)); // ...at 3/4 strength
            Assert.True(Light(x, x + 40, second, 120));           // the name...
            Assert.False(Light(x, x + 40, second, 185));          // ...greyed
            Assert.False(Light(x + 50, x + 104, second + 6, 120)); // no zone text
        }
    }
}
