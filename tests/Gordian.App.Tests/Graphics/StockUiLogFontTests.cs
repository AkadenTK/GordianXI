// tests/Gordian.App.Tests/Graphics/StockUiLogFontTests.cs
using Gordian.App.Graphics;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// The log font's builder on synthetic <c>moji</c> sheets (#376): the native 1-bit sheet, an anti-aliased font mod whose
    /// neighbouring glyph bleeds into the cell (XIView's ROM/119/51), and a double-resolution sheet in the same layout.
    /// </summary>
    public sealed class StockUiLogFontTests
    {
        private const char Glyph = 'l';

        /// <summary>A sheet of 64 cells to a row with <see cref="Glyph"/>'s cell filled by <paramref name="paint"/>.</summary>
        private static DecodedTexture Sheet(int cell, System.Action<System.Action<int, int, byte, byte>> paint) => Sheet(cell, Glyph - 0x20, paint);

        /// <summary>A sheet of 64 cells to a row, up to the row of ∮, with cell <paramref name="index"/> filled.</summary>
        private static DecodedTexture Sheet(int cell, int index, System.Action<System.Action<int, int, byte, byte>> paint)
        {
            int width = 64 * cell, height = 16 * cell;
            var rgba = new byte[width * height * 4];
            int sx = index % 64 * cell, sy = index / 64 * cell;
            paint((x, y, value, alpha) =>
            {
                int i = ((sy + y) * width + sx + x) * 4;
                rgba[i] = rgba[i + 1] = rgba[i + 2] = value;
                rgba[i + 3] = alpha;
            });
            return new DecodedTexture("moji", width, height, rgba);
        }

        /// <summary>The atlas alpha of <see cref="Glyph"/>'s cell at sheet pixel (x, y).</summary>
        private static byte AtlasAlpha(StockUiLogFont font, int x, int y)
        {
            int pad = System.Math.Max(1, font.SourceCell / 16);
            var (cx, cy) = font.CellOrigin(Glyph);
            int ax = cx + pad + x, ay = cy + pad + y;
            return font.Atlas.RgbaPixels[(ay * font.Atlas.Width + ax) * 4 + 3];
        }

        /// <summary>What an added glyph texel of <paramref name="shade"/> puts on screen in a channel: the UI shader's
        /// <c>min(texel * colour * 2, 1)</c>, in 0-255.</summary>
        private static int Added(int shade, byte channel) => (int)System.Math.Round(System.Math.Min(1.0, shade / 255.0 * channel / 255.0 * 2) * 255);

        /// <summary>
        /// The row defaults' ratios at a glyph's grey edge texel (85), by the UI shader's sum: the Basic system row's 1:1:0.42 and
        /// the <c>/echo</c> yellow's 1:1:0.33 with cores at B 160, retail's (#1282, #1347, local LSB).
        /// </summary>
        [Fact]
        public void RowDefaults_GiveRetailsEdgeRatios()
        {
            var basic = StockUiFontColors.Get(StockUiFontColorId.BasicSystem).Default.ToUiColor();
            Assert.InRange(Added(85, basic.B) / (double)Added(85, basic.R), 0.40, 0.44);

            var echo = StockUiFontColors.FixedColor(ChatLogChannel.Echo);
            Assert.Equal(StockUiFontColors.EchoColor, echo);
            Assert.InRange(Added(255, echo.B), 155, 165);
            Assert.Equal(255, Added(170, echo.R));
            Assert.InRange(Added(85, echo.B) / (double)Added(85, echo.R), 0.32, 0.35);
        }

        /// <summary>
        /// <see cref="StockUiLogFont.Draw"/> adds a colour past 0x80 as set (#1347): the Basic system row's <c>C0 C0 50</c> drawn
        /// on the GPU keeps B at 0.42 of R wherever R is not clipped, where a cap at 0x80 drew 0.62. Windows with the retail
        /// install (the offscreen target); GORDIAN_UI_DUMP writes the frame.
        /// </summary>
        [Fact]
        public void Draw_AddsAColourPastTheGlyphsShadeAsSet()
        {
            using var screen = StockUiOffscreen.TryCreate(256, 64);
            if (screen?.LogFont is not { } font) return;
            var color = StockUiFontColors.Get(StockUiFontColorId.BasicSystem).Default.ToUiColor();
            var clear = screen.Render(_ => { });
            var shot = screen.Render(r => font.Draw(r, "Hello world", 8, 8, 2, color, blend: UiBlendMode.Add), "gpu_log_font_basic_system.png");

            double ratios = 0;
            int count = 0;
            for (int y = 0; y < screen.Height; y++)
            {
                for (int x = 0; x < screen.Width; x++)
                {
                    var p = screen.Pixel(shot, x, y);
                    var bg = screen.Pixel(clear, x, y);
                    int r = p.R - bg.R, b = p.B - bg.B;
                    if (r < 60 || p.R >= 250) continue;
                    ratios += b / (double)r;
                    count++;
                }
            }
            Assert.True(count > 20, $"only {count} unclipped glyph pixels");
            Assert.InRange(ratios / count, 0.38, 0.46);
        }

        [Fact]
        public void NativeSheet_MeasuresByInk_AndOutlinesTheMask()
        {
            var sheet = Sheet(16, set =>
            {
                for (int y = 2; y < 14; y++) { set(4, y, 0xF0, 0xFF); set(5, y, 0xF0, 0xFF); }
            });
            var font = StockUiLogFont.Build(sheet, "native")!;
            Assert.Equal(16, font.SourceCell);
            Assert.False(font.IsAntiAliased);
            Assert.Equal(7, font.GetAdvance(Glyph));          // rightmost ink 5 + 2
            Assert.Equal(0xFF, AtlasAlpha(font, 5, 5));
            Assert.Equal(200, AtlasAlpha(font, 6, 5));        // the added dark outline
            Assert.Equal(7, font.GetAdvance(' '));
        }

        /// <summary>
        /// XIView: the glyph's soft dark edge is kept with its own alpha, and the next glyph's edge bleeding into the cell's
        /// last column (alpha 0x90, dark) neither widens the advance nor is drawn.
        /// </summary>
        [Fact]
        public void AntiAliasedSheet_MeasuresTheBrightCore_AndDropsTheNeighboursBleed()
        {
            var sheet = Sheet(16, set =>
            {
                for (int y = 2; y < 14; y++)
                {
                    set(4, y, 0xF0, 0xFF);
                    set(5, y, 0xE0, 0xC0);
                    set(6, y, 0x20, 0x80);   // the glyph's own soft dark edge
                    set(15, y, 0x30, 0x90);  // the next glyph's edge
                }
            });
            var font = StockUiLogFont.Build(sheet, "xiview")!;
            Assert.True(font.IsAntiAliased);
            Assert.Equal(8, font.GetAdvance(Glyph));          // core 5 + 2 + 1, not 15 + 2
            Assert.Equal(0xC0, AtlasAlpha(font, 5, 5));       // the sheet's own alpha
            Assert.Equal(0x80, AtlasAlpha(font, 6, 5));
            Assert.Equal(0, AtlasAlpha(font, 7, 5));          // no added outline
            Assert.Equal(0, AtlasAlpha(font, 15, 5));         // the bleed is left out
        }

        /// <summary>A sheet twice the native size keeps the layout: 32-px cells, advances in 16-px layout pixels.</summary>
        [Fact]
        public void DoubleResolutionSheet_TakesItsCellSizeFromTheSheet()
        {
            var sheet = Sheet(32, set =>
            {
                for (int y = 4; y < 28; y++) for (int x = 8; x < 12; x++) set(x, y, 0xF0, 0xFF);
            });
            var font = StockUiLogFont.Build(sheet, "hires")!;
            Assert.Equal(32, font.SourceCell);
            Assert.Equal(7.5f, font.GetAdvance(Glyph));       // rightmost ink 11 / 2 + 2
        }

        /// <summary>The accented letters' cells run in Latin-1 order from À (cell 622), so é is cell 663 (#1532).</summary>
        [Fact]
        public void AccentedLetters_ComeFromTheirOwnCells()
        {
            var sheet = Sheet(16, 663, set =>
            {
                for (int y = 2; y < 14; y++) for (int x = 1; x < 8; x++) set(x, y, 0xF0, 0xFF);
            });
            var font = StockUiLogFont.Build(sheet, "accents")!;
            Assert.Equal(9, font.GetAdvance('é'));            // rightmost ink 7 + 2
            Assert.Equal(7, font.GetAdvance('è'));            // its neighbour's cell is empty: a space's advance
            var (x, y) = font.CellOrigin('é');
            Assert.Equal(0xFF, font.Atlas.RgbaPixels[((y + 6) * font.Atlas.Width + x + 6) * 4 + 3]);
            Assert.Equal((-1, -1), font.CellOrigin('ā'));     // U+0101 is past the run
        }

        /// <summary>
        /// The curly quotes and the other Windows-1252 punctuation run from € in cell 704, so ’ is cell 722 (#1570); ∮ is cell 1009.
        /// </summary>
        [Theory]
        [InlineData('€', 704)]
        [InlineData('’', 722)]
        [InlineData('“', 723)]
        [InlineData('”', 724)]
        [InlineData('—', 727)]
        [InlineData('¿', 767)]
        [InlineData('∮', 1009)]
        public void Punctuation_ComesFromItsOwnCell(char c, int cell)
        {
            var sheet = Sheet(16, cell, set =>
            {
                for (int y = 2; y < 14; y++) for (int x = 1; x < 5; x++) set(x, y, 0xF0, 0xFF);
            });
            var font = StockUiLogFont.Build(sheet, "punctuation")!;
            Assert.Equal(6, font.GetAdvance(c));              // rightmost ink 4 + 2
            Assert.Equal(7, font.GetAdvance('‘'));            // an empty cell: a space's advance
            Assert.Equal(0, font.GetAdvance('\0'));           // the unassigned codes have no glyph
            Assert.Equal((-1, -1), font.CellOrigin('\u0081'));
        }

        /// <summary>The native ∮ (rightmost ink 10) advances 14 px on retail, not the ink rule's 12 (#1570).</summary>
        [Fact]
        public void Integral_TakesRetailsAdvance_OnTheNativeSheet()
        {
            var sheet = Sheet(16, 1009, set =>
            {
                for (int y = 0; y < 16; y++) for (int x = 6; x < 11; x++) set(x, y, 0xF0, 0xFF);
            });
            Assert.Equal(14, StockUiLogFont.Build(sheet, "integral")!.GetAdvance('∮'));
        }

        [Fact]
        public void SheetOutsideTheLayout_BuildsNoFont()
        {
            Assert.Null(StockUiLogFont.Build(new DecodedTexture("moji", 1000, 2048, new byte[1000 * 2048 * 4]), "bad"));
            Assert.Null(StockUiLogFont.Build(new DecodedTexture("moji", 1024, 160, new byte[1024 * 160 * 4]), "short"));
        }
    }
}
