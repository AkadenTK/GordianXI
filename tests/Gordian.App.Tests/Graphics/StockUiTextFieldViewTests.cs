// tests/Gordian.App.Tests/Graphics/StockUiTextFieldViewTests.cs
using Gordian.App.Graphics;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>How the shared typed field scrolls (<see cref="StockUiTextFieldView"/>).</summary>
    public class StockUiTextFieldViewTests
    {
        /// <summary>Whole characters go off the left, only as many as the caret needs (#1494): 37 digits of 9 px fit 335 px.</summary>
        [Theory]
        [InlineData(37, 37, 0)]
        [InlineData(38, 38, 9)]
        [InlineData(40, 40, 27)]
        [InlineData(40, 20, 0)]
        [InlineData(0, 0, 0)]
        public void ShiftOf_ScrollsByWholeCharacters(int length, int caret, float shift) =>
            Assert.Equal(shift, StockUiTextFieldView.ShiftOf(new string('8', length), caret * 9, 335, StockUiTextLayout.FixedAdvance(9)));
    }
}
