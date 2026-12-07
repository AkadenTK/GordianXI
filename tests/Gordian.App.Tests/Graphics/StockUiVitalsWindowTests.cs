// tests/Gordian.App.Tests/Graphics/StockUiVitalsWindowTests.cs
using System;
using Gordian.App.Graphics;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>The engaged HP / MP / TP block (#391) and the pending-invite orb (#397) rendered from the retail DATs on D3D11 (GORDIAN_UI_DUMP writes the frames).</summary>
    public class StockUiVitalsWindowTests
    {
        [Fact]
        public void RendersVitalsBlockAtThePalettesAuthoredPlace()
        {
            using var screen = StockUiOffscreen.TryCreate(640, 200);
            if (screen == null) return;

            StockUiPlacement? at = null;
            screen.Render(r => at = StockUiVitalsWindow.Draw(r, screen.Library, screen.Font, 9999, 9999, 1400, 2794, 3000, 1, screen.Width, screen.Height), "gpu_vitals_block.png");

            Assert.NotNull(at);
            Assert.Equal(16, at!.Value.X);
            Assert.Equal(48, at.Value.Y);
        }

        [Fact]
        public void DrawsTheHpLabelInTheTemplatesPink()
        {
            using var screen = StockUiOffscreen.TryCreate(640, 200);
            if (screen == null) return;
            var shot = RenderBlock(screen, 3000);

            // The H's crossbar (frames #8 at the frame's (4, 8): row 60, x 22-26) is pink (151, 105, 108 in retail), not white.
            var p = screen.Pixel(shot, 24, 60);
            Assert.True(p.R > 150 && p.R > p.G + 40 && p.R > p.B + 40, $"HP label {p}");
        }

        [Fact]
        public void DrawsTheMpFillPeachAndTheEmptyShareThroughTheBody()
        {
            using var screen = StockUiOffscreen.TryCreate(640, 200);
            if (screen == null) return;
            var shot = RenderBlock(screen, 3000);

            // The MP row (rows 66-73, the body from x 42) is half full: peach fill (255, 196, 155 in retail) on its left...
            var fill = screen.Pixel(shot, 50, 69);
            Assert.True(fill.R > 220 && fill.G is > 160 and < 225 && fill.B < fill.G - 20, $"MP fill {fill}");
            // ...and the window seen through the added body on its right, not the old opaque lavender (139, 141, 187).
            var empty = screen.Pixel(shot, 95, 69);
            Assert.True(empty.B is > 80 and < 175 && empty.G < 150 && empty.R < fill.R - 60, $"MP empty share {empty}");
        }

        [Fact]
        public void RightAlignsTheValuesToTheTemplatesEdge()
        {
            using var screen = StockUiOffscreen.TryCreate(640, 200);
            if (screen == null) return;
            var shot = RenderBlock(screen, 3000);

            // "9999" at full size, set a pixel tighter, ends at the template's x 119 (screen 139): the last 9's right stroke on
            // x 137 (at fontshp's own advances it ended on 136, 4 px further left without the tracking's correction), nothing
            // right of the edge.
            Assert.True(screen.HasLightPixel(shot, 137, 139, 58) || screen.HasLightPixel(shot, 137, 139, 59));
            Assert.False(screen.HasLightPixel(shot, 140, 144, 58) || screen.HasLightPixel(shot, 140, 144, 60));
        }

        [Fact]
        public void DrawsTheFullTpLayerUnderAHalfFill()
        {
            using var screen = StockUiOffscreen.TryCreate(640, 200);
            if (screen == null) return;
            var shot = RenderBlock(screen, 1500);

            // At 1500 TP (unpulsed at time 0) the cyan fill takes the left half and the full blue layer shows under the right.
            var under = screen.Pixel(shot, 95, 79);
            Assert.True(under.B > 220 && under.B > under.R + 80, $"TP layer under the fill {under}");
        }

        /// <summary>The block at full HP, half MP and <paramref name="tp"/>, at time 0 (no pulse).</summary>
        private static byte[] RenderBlock(StockUiOffscreen screen, int tp) =>
            screen.Render(r => StockUiVitalsWindow.Draw(r, screen.Library, screen.Font, 9999, 9999, 1400, 2794, tp, 1, screen.Width, screen.Height),
                $"gpu_vitals_block_{tp}.png");

        [Fact]
        public void GaugeShareFollowsTheValues()
        {
            Assert.Equal(50, StockUiVitalsWindow.Percent(1400, 2800));
            Assert.Equal(0, StockUiVitalsWindow.Percent(5, 0));
            Assert.Equal(100, StockUiVitalsWindow.Percent(20, 10));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(500, 50)]
        [InlineData(999, 99)]
        [InlineData(1000, 100)]
        [InlineData(1001, 0)]
        [InlineData(1500, 50)]
        [InlineData(2000, 100)]
        [InlineData(2466, 46)]
        [InlineData(3000, 100)]
        [InlineData(3500, 100)]
        public void TpGaugeFillsOncePerThousand(int tp, int percent)
        {
            Assert.Equal(percent, StockUiVitalsWindow.TpGaugeAt(tp, 0).Percent);
        }

        [Fact]
        public void TpGaugeRefillsInTheNextLayerOverTheFullOne()
        {
            var none = StockUiPartyWindow.NoGaugeLayer;
            Assert.Equal(new StockUiVitalsWindow.TpGauge(50, StockUiVitalsWindow.TpBlue, none), StockUiVitalsWindow.TpGaugeAt(500, 0));
            Assert.Equal(new StockUiVitalsWindow.TpGauge(100, StockUiVitalsWindow.TpCyan, StockUiVitalsWindow.TpBlue), StockUiVitalsWindow.TpGaugeAt(1000, 0));
            Assert.Equal(new StockUiVitalsWindow.TpGauge(0, StockUiVitalsWindow.TpCyan, StockUiVitalsWindow.TpBlue), StockUiVitalsWindow.TpGaugeAt(1001, 0));
            Assert.Equal(new StockUiVitalsWindow.TpGauge(46, StockUiVitalsWindow.TpPale, StockUiVitalsWindow.TpTeal), StockUiVitalsWindow.TpGaugeAt(2466, 0));
            Assert.Equal(StockUiVitalsWindow.TpLavender, StockUiVitalsWindow.TpGaugeAt(3000, 0).Fill);
        }

        [Fact]
        public void TpGaugePulsesOnlyFromAThousand()
        {
            Assert.Equal(StockUiVitalsWindow.TpGaugeAt(999, 0), StockUiVitalsWindow.TpGaugeAt(999, StockUiVitalsWindow.TpFlashPeriod / 2));

            // Half a cycle in, each part has eased to its dim colour: the fill to the next colour down, the layer under it faded
            // out in its own colour (alpha 0), leaving the gauge's body.
            var dim = StockUiVitalsWindow.TpGaugeAt(1500, StockUiVitalsWindow.TpFlashPeriod / 2);
            Assert.Equal(StockUiVitalsWindow.TpTeal, dim.Fill);
            Assert.Equal(StockUiVitalsWindow.TpBlue with { A = 0 }, dim.Under);
            Assert.Equal(StockUiVitalsWindow.TpLavender, StockUiVitalsWindow.TpGaugeAt(2500, StockUiVitalsWindow.TpFlashPeriod / 2).Fill);
            Assert.Equal(StockUiVitalsWindow.TpLavender with { A = 0 }, StockUiVitalsWindow.TpGaugeAt(3000, StockUiVitalsWindow.TpFlashPeriod / 2).Fill);

            // A quarter cycle in, the fading layer is half see-through but keeps its colour.
            var half = StockUiVitalsWindow.TpGaugeAt(3000, StockUiVitalsWindow.TpFlashPeriod / 4).Fill;
            Assert.Equal(StockUiVitalsWindow.TpLavender with { A = 0x40 }, half);
        }

        [Theory]
        [InlineData(1500)]
        [InlineData(2500)]
        [InlineData(3000)]
        public void TpPulseIsASmoothLowFrequencyEase(int tp)
        {
            Assert.True(1 / StockUiVitalsWindow.TpFlashPeriod < 3);
            // No step between neighbouring frames (60 fps) in any channel of either part, alpha included: a cosine ease over half a
            // period moves at most pi / 48 (6.5%) of its swing a frame, and the widest swing is a layer fading out (alpha 0x80 to 0).
            var previous = StockUiVitalsWindow.TpGaugeAt(tp, 0);
            int max = 0;
            for (double t = 1.0 / 60; t < 2; t += 1.0 / 60)
            {
                var g = StockUiVitalsWindow.TpGaugeAt(tp, t);
                foreach (var (a, b) in new[] { (g.Fill, previous.Fill), (g.Under, previous.Under) })
                {
                    max = Math.Max(max, Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Max(Math.Abs(a.B - b.B), Math.Abs(a.A - b.A)))));
                }
                previous = g;
            }
            Assert.True(max <= 0x80 / 12, $"largest per-frame step {max}");
        }

        [Fact]
        public void RendersPartyWindowWithThePendingInviteIcon()
        {
            using var screen = StockUiOffscreen.TryCreate(640, 200);
            if (screen == null) return;
            Assert.True(screen.Library.TryGetMenu("ptw0", out var menu));
            var f = menu.Frame;
            var placement = StockUiLayout.Place(f.Anchor, f.X, f.Y, f.Width, f.Height, 1, screen.Width, screen.Height);
            var shot = screen.Render(r =>
            {
                r.DrawMenu(menu, placement, includeButtons: false);
                StockUiPartyWindow.DrawInviteIcon(r, screen.Font, placement);
            }, "gpu_party_invite_icon.png");

            // Some pixel of the icon's box differs from the grey window frame behind it.
            int x0 = (int)(placement.X + StockUiPartyWindow.InviteIconX), y0 = (int)(placement.Y + StockUiPartyWindow.InviteIconY);
            bool greenFound = false;
            for (int y = y0; y < y0 + 12 && !greenFound; y++)
            {
                for (int x = x0; x < x0 + 12; x++)
                {
                    var (red, green, blue) = screen.Pixel(shot, x, y);
                    if (green > red + 40 && green > blue + 40 && green > 120) { greenFound = true; break; }
                }
            }
            Assert.True(greenFound, "expected the icon's green '!'");
        }
    }
}
