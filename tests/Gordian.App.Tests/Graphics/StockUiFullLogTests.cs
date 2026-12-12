// tests/Gordian.App.Tests/Graphics/StockUiFullLogTests.cs
using Gordian.App.Graphics;
using Gordian.Core.Resources.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>The full-screen log's place, page and scrollbar against retail (#1083).</summary>
    public class StockUiFullLogTests
    {
        /// <summary>
        /// The full-screen log stands at the <c>fulllog</c> window's authored y, 2 px under the help bar that stays up over it,
        /// and moves down with a larger help bar (#1083, #621); the log's help bar reads retail's lines (#1083).
        /// </summary>
        [Fact]
        public void TheFullLog_StandsUnderTheHelpBar()
        {
            Gordian.Tests.Shared.RetailData.SkipIfMissing();
            var rm = new Gordian.Core.Resources.ResourceManager(Gordian.Tests.Shared.RetailData.GameDirectory!);
            rm.InitializeFileTable();
            var library = UiResourceLibrary.Load(rm);
            Assert.NotNull(library);
            Assert.Equal(48, StockUiChatWindow.FullLogTop(library!, 1, 1, 1920, 1080), 3);
            Assert.Equal(96, StockUiChatWindow.FullLogTop(library!, 2, 2, 1920, 1080), 3);
            // The help bar at 1.5x ends at 69: the log 2 px under it.
            Assert.Equal(71, StockUiChatWindow.FullLogTop(library!, 1.5f, 1, 1920, 1080), 3);

            Assert.True(rm.TryGetString(Gordian.Core.Resources.Models.DMsgCategory.MenuTitles, StockUiChatWindow.LogHelpTitle, out var title));
            Assert.Equal("Log Window", title);
            Assert.True(rm.TryGetString(Gordian.Core.Resources.Models.DMsgCategory.MenuHelp, StockUiChatWindow.LogHelpText, out var help));
            Assert.Equal("Press the confirm button to display full-screen log window.", help);
        }

        /// <summary>
        /// A tall full log uses at most 50 rows, held against the bottom with the top left empty; a short one uses every row
        /// that fits above the bottom room (retail at 1920 x 1080 showed 50 of about 63, #1083).
        /// </summary>
        [Fact]
        public void ThePage_IsAtMostFiftyRows_HeldAtTheBottom()
        {
            float RowsHeight(int rows) => StockUiChatWindow.RowTop + rows * StockUiChatWindow.RowPitch + StockUiChatWindow.BottomPadding;
            Assert.Equal((63, 50), StockUiChatWindow.FullLogPage(RowsHeight(63), StockUiChatWindow.BottomPadding));
            Assert.Equal((50, 50), StockUiChatWindow.FullLogPage(RowsHeight(50), StockUiChatWindow.BottomPadding));
            Assert.Equal((20, 20), StockUiChatWindow.FullLogPage(RowsHeight(20), StockUiChatWindow.BottomPadding));
            Assert.Equal((1, 1), StockUiChatWindow.FullLogPage(0, StockUiChatWindow.BottomPadding));
        }

        /// <summary>
        /// The scrollbar shows only while a line of the tab is not wholly on the page (one out of view, or a wrapped line cut at
        /// the top) or the page is scrolled back; with every line in view there is none, as in retail (#1083).
        /// </summary>
        [Fact]
        public void TheScrollbar_ShowsOnlyWithLinesOutOfView()
        {
            Assert.False(StockUiChatWindow.ShowsFullLogScrollbar(total: 12, wholeLines: 12, scroll: 0));
            Assert.True(StockUiChatWindow.ShowsFullLogScrollbar(total: 70, wholeLines: 50, scroll: 0));
            Assert.True(StockUiChatWindow.ShowsFullLogScrollbar(total: 49, wholeLines: 48, scroll: 0)); // the oldest line cut
            Assert.True(StockUiChatWindow.ShowsFullLogScrollbar(total: 70, wholeLines: 50, scroll: 5));
        }
    }
}
