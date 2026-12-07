// tests/Gordian.App.Tests/Graphics/StockUiItemRacesRetailDataTests.cs
using Gordian.App.Graphics;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Ui;
using Gordian.Tests.Shared;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// The male and female signs of the item info window's race shorthand ("All ♂", "H♀", #893) in the retail log font.
    /// Skipped without the game install.
    /// </summary>
    public sealed class StockUiItemRacesRetailDataTests
    {
        private static StockUiLogFont LoadLogFont()
        {
            var rm = new ResourceManager(RetailData.SkipIfMissing());
            rm.InitializeFileTable();
            var library = UiResourceLibrary.Load(rm);
            Assert.NotNull(library);
            var font = StockUiLogFont.FromLibrary(library!);
            Assert.NotNull(font);
            return font!;
        }

        /// <summary>
        /// <c>moji</c> cells 168 (♂, CP932 0x8189) and 169 (♀, 0x818A): ♂'s ink runs over columns 1-14 and ♀'s over 2-12 of
        /// their cells (a dump of the English menu DAT's sheet, 2026-12-07), so they advance 16 and 14 px. Retail's ♂ is about
        /// 12 px of ink after "All ", starting 11 px after the "l".
        /// </summary>
        [Fact]
        public void LogFont_DrawsTheSexSigns()
        {
            var font = LoadLogFont();
            Assert.Equal(16, font.GetAdvance('♂'));
            Assert.Equal(14, font.GetAdvance('♀'));
        }
    }
}
