// tests/Gordian.App.Tests/Graphics/StockUiStatusCursorTests.cs
using System.Linq;
using Gordian.App.Graphics;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>The mouse over the status icons while they are selected (#952): which icon is under the pointer.</summary>
    public class StockUiStatusCursorTests
    {
        /// <summary>A two-row <c>buff</c> grid: 24-px slots, 26 px apart, nine to a row.</summary>
        private static readonly UiMenuDefinition Grid = new()
        {
            Buttons = Enumerable.Range(0, 18)
                .Select(i => new UiMenuButton { X = (short)(26 * (i % 9)), Y = (short)(26 * (i / 9)), Width = 24, Height = 24 })
                .ToList(),
        };

        [Theory]
        [InlineData(100 + 2 * 1, 50 + 2 * 1, 0)]          // inside the first slot
        [InlineData(100 + 2 * 24.5f, 50 + 2 * 5, 0)]      // the first half of the gap belongs to the icon on its left
        [InlineData(100 + 2 * 25.5f, 50 + 2 * 5, 1)]      // the second half to the icon on its right
        [InlineData(100 + 2 * 60, 50 + 2 * 30, 11)]       // row 2, third icon
        [InlineData(100 + 2 * 90, 50 + 2 * 30, -1)]       // past the icons in use
        [InlineData(100 - 2 * 3, 50 + 2 * 5, -1)]         // left of the grid
        public void StatusIconAt_FindsTheIconUnderThePointer(float x, float y, int expected)
        {
            var placement = new StockUiPlacement(100, 50, 2, false);
            Assert.Equal(expected, StockUiTargetWindow.StatusIconAt(Grid, placement, 12, x, y));
        }
    }
}
