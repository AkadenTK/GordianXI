// tests/Gordian.App.Tests/Graphics/StockUiWindowPlacementTests.cs
using System.Collections.Generic;
using Gordian.App.Graphics;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>The shared window placement rules (#418): companions at their authored offset, windows on the log's top edge.</summary>
    public class StockUiWindowPlacementTests
    {
        [Fact]
        public void Beside_KeepsTheAuthoredOffsetAtTheParentsScale()
        {
            var parent = new UiMenuFrame { X = 16, Y = 48 };
            var at = StockUiWindowPlacement.Beside(new StockUiPlacement(100, 200, 2, false), parent, 130, 240);
            Assert.Equal(new StockUiPlacement(100 + 114 * 2, 200 + 192 * 2, 2, false), at);
        }

        [Fact]
        public void TopOnLog_SitsOnWindow1_ElseTheScreensBottom_ElseTheFallback()
        {
            // On Window 1's top edge.
            Assert.Equal(700 - 72, StockUiWindowPlacement.TopOnLog(new StockUiScreen(1280, 900, 700), 1, 72, 240));
            // The log hidden: the screen's bottom less the margin, or the window's own place when it has one.
            Assert.Equal(900 - StockUiWindowPlacement.BottomMargin * 2 - 72, StockUiWindowPlacement.TopOnLog(new StockUiScreen(1280, 900, null), 2, 72, 240));
            Assert.Equal(500, StockUiWindowPlacement.TopOnLog(new StockUiScreen(1280, 900, null), 1, 72, 240, hiddenLogTop: 500));
            // No screen: the authored place; never above the top.
            Assert.Equal(240, StockUiWindowPlacement.TopOnLog(default, 1, 72, 240));
            Assert.Equal(0, StockUiWindowPlacement.TopOnLog(new StockUiScreen(1280, 900, 40), 1, 72, 240));
            Assert.False(StockUiWindowPlacement.HasScreen(default));
        }

        [Fact]
        public void AnEventQuestion_StandsOnTheLog_AndRisesWithIt()
        {
            // #1175: retail's question box ends on Window 1's top border at any line count, 16 px higher a line.
            var query = new UiMenuDefinition
            {
                Name = StockUiMenuController.QueryMenu,
                Frame = new UiMenuFrame { X = 16, Y = 208, Width = 366, Height = 88, Anchor = UiAnchor.BottomLeft },
                Buttons = new List<UiMenuButton> { new() { ButtonId = 1, X = 28, Y = 28, Width = 132, Height = 16 } },
            };
            var menus = new StockUiMenuController { Library = UiResourceLibrary.FromDefinitions(new[] { query }) };
            var open = menus.OpenQuery(new[] { "What do you want to know about?" },
                new[] { new StockUiQueryOption(1, "Nothing."), new StockUiQueryOption(2, "Something.") }, 0, _ => { });
            Assert.NotNull(open);
            Assert.True(StockUiWindowPlacement.StandsOnLog(open));

            // The 4-, 8- and 9-line logs' top borders and the box's bottom one above them (retail: 995/992, 931/928, 915/912).
            foreach (float logTop in new[] { 993f, 929f, 913f })
                Assert.Equal(logTop - open.Menu.Frame.Height, StockUiWindowPlacement.TopOnWindow1(open.Menu.Frame, logTop, 1, 1080));
            // Kept on screen when the log stands higher than the box is tall.
            Assert.Equal(0, StockUiWindowPlacement.TopOnWindow1(open.Menu.Frame, 40, 1, 1080));
        }
    }
}
