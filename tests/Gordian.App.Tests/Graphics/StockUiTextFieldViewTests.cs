// tests/Gordian.App.Tests/Graphics/StockUiTextFieldViewTests.cs
using Gordian.App.Graphics;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>How a line being typed scrolls, and where the search comment box cuts the others, with retail's 9-px digits (#1494).</summary>
    public class StockUiTextFieldViewTests
    {
        /// <summary>
        /// The retail comment box's own steps (local LSB, 2026-12-21): 40 digits typed, five Lefts, the caret a character into
        /// the view, Home, 39 Rights, three Backspaces.
        /// </summary>
        [Theory]
        [InlineData(37, 37, 0, 0, 37)]
        [InlineData(40, 40, 0, 3, 40)]
        [InlineData(40, 35, 3, 3, 40)]
        [InlineData(40, 4, 3, 3, 40)]
        [InlineData(40, 0, 3, 0, 37)]
        [InlineData(40, 39, 0, 2, 39)]
        [InlineData(37, 36, 2, 2, 37)]
        [InlineData(0, 0, 0, 0, 0)]
        public void VisibleRange_StaysUntilTheCaretLeavesIt(int length, int caret, int from, int start, int end) =>
            Assert.Equal((start, end), StockUiChatWindow.VisibleRange(_ => 9, new string('8', length), caret, StockUiCommentWindow.TypedWidth, from));

        [Theory]
        [InlineData(35, "")]
        [InlineData(36, "...")]
        public void IdleCommentLine_IsCutPastThirtyFiveDigits(int length, string dots) =>
            Assert.Equal(new string('8', 35) + dots,
                ChatLogText.Plain(new string('8', length)).CutTo(StockUiCommentWindow.IdleWidth, StockUiTextLayout.FixedAdvance(9)).Text);
    }
}
