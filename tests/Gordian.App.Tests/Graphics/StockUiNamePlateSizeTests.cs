// tests/Gordian.App.Tests/Graphics/StockUiNamePlateSizeTests.cs
using Gordian.App.Graphics;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// A name plate's size by view depth, as retail sizes it (#1021: both clients posed at the same eye in Bastok Mines,
    /// 2026-12-10, 1920 x 1080). Retail's capitals were 21 px tall at 3-5 yalms, 17 at 7, 12 at 10, 8-9 at 14, 6-7 at 20
    /// and 5 at 28; the fontshp capital is 9 font pixels tall.
    /// </summary>
    public class StockUiNamePlateSizeTests
    {
        private const float CapitalFontPixels = 9;

        [Theory]
        [InlineData(3f, 21f)]
        [InlineData(5f, 21f)]
        [InlineData(7f, 17f)]
        [InlineData(10f, 12f)]
        [InlineData(14f, 8.8f)]
        [InlineData(20f, 6.5f)]
        [InlineData(28f, 5f)]
        public void CapitalHeight_FollowsRetailByDepth(float depth, float pixels)
        {
            Assert.Equal(pixels, StockUiNamePlates.ScaleFor(depth, 1080) * CapitalFontPixels, 0.35f);
        }

        [Fact]
        public void FarPlates_KeepShrinking()
        {
            // No lower limit: retail's plates still shrink past 25 yalms, where the old 1-pixel floor kept GordianXI's large.
            Assert.True(StockUiNamePlates.ScaleFor(40, 1080) < StockUiNamePlates.ScaleFor(28, 1080));
            Assert.True(StockUiNamePlates.ScaleFor(28, 1080) < 1f);
        }

        [Fact]
        public void Size_ScalesWithScreenHeightAndTheSizeSetting()
        {
            float at1080 = StockUiNamePlates.ScaleFor(10, 1080);
            Assert.Equal(at1080 * 2, StockUiNamePlates.ScaleFor(10, 2160), 0.001f);
            Assert.Equal(at1080 * 1.5f, StockUiNamePlates.ScaleFor(10, 1080, 1.5f), 0.001f);
            // The cap applies before the size setting, so a magnified plate (the sub-target's, #356) still doubles up close.
            Assert.Equal(StockUiNamePlates.MaxScale * 2, StockUiNamePlates.ScaleFor(2, 1080, 2f), 0.001f);
        }
    }
}
