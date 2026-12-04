// tests/Gordian.App.Tests/Graphics/StockUiPeopleWindowFontTests.cs
using Gordian.App.Graphics;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// The search list's text in the retail log font (#642, #643), measured without a GPU: the jobs column's glyphs fit the
    /// monospaced cells retail draws them in, and the truncation note's reference mark has a glyph.
    /// </summary>
    public sealed class StockUiPeopleWindowFontTests
    {
        private static StockUiLogFont? LoadLogFont()
        {
            RetailData.SkipIfMissing();
            var rm = new ResourceManager(RetailData.GameDirectory!);
            rm.InitializeFileTable();
            return UiResourceLibrary.Load(rm) is { } library ? StockUiLogFont.FromLibrary(library) : null;
        }

        [Fact]
        public void JobsColumn_GlyphsFitTheirCells_AndTheRowEndsBeforeTheEmblem()
        {
            var font = LoadLogFont();
            Assert.NotNull(font);
            const float InkGap = 2; // the advance runs 2 px past the ink
            // The job codes' letters, the digits and the slash fill at most their cell, except W (9.1 px), which runs about a pixel
            // into each neighbour's margin.
            foreach (char c in "ABCDEFGHIJKLMNOPQRSTUVXYZ0123456789/")
                Assert.True((font!.GetAdvance(c) - InkGap) * StockUiPeopleWindow.JobsScale <= StockUiPeopleWindow.JobsCellWidth, $"'{c}' is wider than its cell");
            Assert.True((font!.GetAdvance('W') - InkGap) * StockUiPeopleWindow.JobsScale <= StockUiPeopleWindow.JobsCellWidth + 2.5f);

            // Every row is as wide: 14 cells and the two brackets (retail, 2026-12-03: 16 characters over 106 px, image-54).
            string row = StockUiPeople.JobsColumn(5, 75, 13, 37, 1, null);
            float width = 0;
            foreach (char c in row) width += c is '[' or ']' ? font!.GetAdvance(c) * StockUiPeopleWindow.JobsScale : StockUiPeopleWindow.JobsCellWidth;
            Assert.InRange(width, 100, StockUiPeopleWindow.RankBoxX - StockUiPeopleWindow.JobsX - 2);
        }

        [Fact]
        public void LogFont_DrawsTheReferenceMark()
        {
            // moji cell 197 (CP932 0x81A6) opens the search's truncation note, "(※ Note: The list of people found has been truncated.)" (#643).
            var font = LoadLogFont();
            Assert.NotNull(font);
            Assert.InRange(font!.GetAdvance('※'), 8, 18);
        }
    }
}
