// src/Gordian.App/Graphics/StockUiVitalsWindow.cs
using System;
using System.Globalization;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Ui;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// The player's own HP / MP / TP block that retail draws at the top left, under the help bar, while engaged (#391): the
    /// menu DAT's <c>gaugewin</c> frame (16,48, 128 x 44) with three rows, each a label, a gauge and the value right-aligned.
    /// The macro palette moves right by <see cref="StockUiMacroWindow.CombatShift"/> to make room.
    /// <para>
    /// The rows are the menu DAT's <c>frames</c> #8 template, placed at the frame's (4, 8) (#734: the retail client under
    /// Ashita on LSB, West Ronfaure, 2026-11-30 and 2026-12-06, 1920 x 1080 at UI scale 1, matches it to the pixel): the
    /// <c>font</c> texture's bold italic H / M / T and P glyphs tinted pink, olive and slate (the template's own colours),
    /// rows 10 px apart, and per row a gauge 18 px right of the labels (<see cref="StockUiPartyWindow.DrawGauge"/>, its fill on
    /// the body's top six rows). The MP gauge is peach here, not the party window's pale green; the values are
    /// <c>fontshp</c> at full size and a pixel tighter, ending 119 px right of the template. The TP gauge fills in layers
    /// of 1,000 TP (#711, <see cref="TpGaugeAt"/>). The row of three small round icons under the block is not drawn.
    /// </para>
    /// </summary>
    public static class StockUiVitalsWindow
    {
        public const string MenuName = "gaugewin";

        /// <summary>The TP the gauge counts as one full bar: it fills once per 1,000 TP and refills in the next layer's colour (#711).</summary>
        public const int TpPerLayer = 1000;

        // TP gauge tints (half scale), measured at the strip's brightest row in the retail capture of 2026-11-30 (#711: the
        // retail client under Ashita on LSB, West Ronfaure, engaged, TP set from 0 to 3000) and halved, red also divided by
        // the strip's 0.87 red at that row (a 0x3A red tint, 116 doubled, drew as 101); channels that read
        // 255 are taken as full. With the fill sampling the bar (#734), the blue's red draws 125-129 at x 60; retail's reads
        // 120-138 there.

        /// <summary>The first layer, 0-999 TP: blue (116, 184, 250).</summary>
        public static readonly UiColor TpBlue = new(0x43, 0x5C, 0x7D, 0x80);

        /// <summary>The second layer's fill, 1000-1999 TP: cyan (113, 253, 255).</summary>
        public static readonly UiColor TpCyan = new(0x41, 0x7F, 0x80, 0x80);

        /// <summary>The second layer under the third (2000-2999 TP), and where the cyan fill dims to: teal (117, 225, 212).</summary>
        public static readonly UiColor TpTeal = new(0x43, 0x71, 0x6A, 0x80);

        /// <summary>The third layer's fill, 2000-2999 TP: pale cyan (154, 255, 255).</summary>
        public static readonly UiColor TpPale = new(0x58, 0x80, 0x80, 0x80);

        /// <summary>The bar at 3000 TP, and where the pale fill dims to: lavender (157, 182, 255).</summary>
        public static readonly UiColor TpLavender = new(0x5A, 0x5B, 0x80, 0x80);

        /// <summary>
        /// At this much TP a weapon skill can be used and the TP gauge pulses: each layer eases from its colour to a dimmer
        /// one and back (<see cref="TpLayers"/>).
        /// </summary>
        public const int WeaponSkillTp = 1000;

        /// <remarks>
        /// A smooth cosine ease, 1.25 cycles a second. Retail flickers much faster (a dip about every 0.135 s, 4 frames at its
        /// 30 fps, in the #711 capture); #711 kept this slower pulse on purpose, as the maintainer set it in the #391 rounds,
        /// well under the 3 flashes a second photosensitivity guidance such as WCAG 2.3.1 allows.
        /// </remarks>
        public const double TpFlashPeriod = 0.8;

        /// <summary>
        /// The TP gauge's layers by <c>tp / 1000</c>: the fill's colour and the colour it dims to, and the full layer under it,
        /// which fades out. The 0-999 layer is steady; the 3000 bar is always full, so nothing shows under it.
        /// </summary>
        private static readonly (UiColor Fill, UiColor FillDim, UiColor Under)[] TpLayers =
        {
            (TpBlue, TpBlue, StockUiPartyWindow.NoGaugeLayer),
            (TpCyan, TpTeal, TpBlue),
            (TpPale, TpLavender, TpTeal),
            (TpLavender, StockUiPartyWindow.NoGaugeLayer, StockUiPartyWindow.NoGaugeLayer),
        };

        /// <summary>
        /// What the TP gauge shows: the filled share (0-100), its colour, and the full layer drawn under it
        /// (<see cref="StockUiPartyWindow.NoGaugeLayer"/> for none: the gauge's body shows).
        /// </summary>
        public readonly record struct TpGauge(int Percent, UiColor Fill, UiColor Under);

        /// <summary>
        /// The TP gauge at <paramref name="tp"/> and <paramref name="seconds"/> (#711, the retail capture of 2026-11-30): the
        /// bar fills once per 1,000 TP, then fills again from empty in the next layer's colour over the full layer below it.
        /// At exactly 1000, 2000 or 3000 the bar is full in the new layer's colour, so 1000 shows a full cyan bar and 1001 a
        /// blue one. (Retail also showed 2001 as a full pale bar but 2002 as an empty one, an off-by-one not copied here.)
        /// From <see cref="WeaponSkillTp"/> both parts pulse together.
        /// </summary>
        public static TpGauge TpGaugeAt(int tp, double seconds)
        {
            tp = Math.Max(tp, 0);
            int layer = Math.Min(tp / TpPerLayer, TpLayers.Length - 1);
            int into = tp - layer * TpPerLayer;
            bool full = layer == TpLayers.Length - 1 || (layer > 0 && into == 0);
            int percent = full ? 100 : Percent(into, TpPerLayer);
            var (fill, fillDim, under) = TpLayers[layer];
            if (tp < WeaponSkillTp) return new TpGauge(percent, fill, under);

            float t = 0.5f - 0.5f * (float)Math.Cos(2 * Math.PI * seconds / TpFlashPeriod);
            return new TpGauge(percent, Mix(fill, fillDim, t), Mix(under, StockUiPartyWindow.NoGaugeLayer, t));
        }

        /// <summary>Eases <paramref name="a"/> toward <paramref name="b"/>; toward no layer (alpha 0) it fades out in its own colour.</summary>
        private static UiColor Mix(UiColor a, UiColor b, float t)
        {
            if (b.A == 0) b = a with { A = 0 };
            byte Channel(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
            return new UiColor(Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B), Channel(a.A, b.A));
        }

        /// <summary>The <c>frames</c> image the rows come from: the labels, and the gauges' places (#734).</summary>
        public const int TemplateImage = 8;

        /// <summary>
        /// Where the template sits in the frame, its gauges' left edge and row pitch in it, the values' right edge, their top
        /// against the row's and the pixel their glyphs are set closer than fontshp's advances (#734, the retail captures above:
        /// labels from x 20, gauges from 38 and rows from y 56 on screen, values ending at x 137 with their tops on the
        /// gauges'). <c>GaugeX</c> and <c>RowPitch</c> are the template's own gauge parts' places (its left half-balls at
        /// (18, 0), (18, 10), (18, 20)); the gauges are drawn by <see cref="StockUiPartyWindow.DrawGauge"/> rather than from
        /// those parts, as each needs its fill, the TP layer under it and the measured body strength, and they keep their
        /// places when the DAT has no <c>frames</c> group.
        /// </summary>
        private const float TemplateX = 4, TemplateY = 8, GaugeX = 18, RowPitch = 10, ValueRight = 119, ValueDy = -1, ValueTracking = -1;

        /// <summary>The MP gauge's peach: (255, 196, 155) on the bar's white fourth row (#734, at 21% and 83% MP).</summary>
        public static readonly UiColor MpGaugeColor = new(0x80, 0x62, 0x4E, 0x80);

        /// <summary>The block's rows' gauge fill, 0-100.</summary>
        public static int Percent(int value, int max) => max > 0 ? Math.Clamp((int)((long)value * 100 / max), 0, 100) : 0;

        /// <summary>
        /// Draws the block at its authored place; returns where, or null when the menu DAT has no <c>gaugewin</c>.
        /// </summary>
        public static StockUiPlacement? Draw(StockUiRenderer renderer, UiResourceLibrary library, UiFont font,
            int hp, int maxHp, int mp, int maxMp, int tp, float scale, uint width, uint height, double seconds = 0)
        {
            if (!library.TryGetMenu(MenuName, out var menu)) return null;
            var f = menu.Frame;
            var at = StockUiLayout.Place(f.Anchor, f.X, f.Y, f.Width, f.Height, scale, width, height);
            renderer.DrawMenu(menu, at, includeButtons: false);

            float x = at.X + TemplateX * scale, y = at.Y + TemplateY * scale;
            if (library.TryGetGroup(StockUiStatus.CraftFrameGroup, out var frames) && TemplateImage < frames.Images.Count)
            {
                // The template's labels; its gauge parts are the gauges DrawRow draws.
                foreach (var part in frames.Images[TemplateImage].Parts)
                {
                    if (part.TrimmedTextureName != "gauge") renderer.DrawPart(part, x, y, scale);
                }
            }

            DrawRow(renderer, font, x, y, 0, hp, Percent(hp, maxHp), StockUiPartyWindow.HpGaugeColor, StockUiPartyWindow.NoGaugeLayer, scale);
            DrawRow(renderer, font, x, y, 1, mp, Percent(mp, maxMp), MpGaugeColor, StockUiPartyWindow.NoGaugeLayer, scale);
            var tpGauge = TpGaugeAt(tp, seconds);
            DrawRow(renderer, font, x, y, 2, tp, tpGauge.Percent, tpGauge.Fill, tpGauge.Under, scale);
            return at;
        }

        private static void DrawRow(StockUiRenderer renderer, UiFont font, float x, float y, int row, int value, int percent, UiColor gauge,
            UiColor under, float s)
        {
            float top = y + row * RowPitch * s;
            StockUiPartyWindow.DrawGauge(renderer, x + GaugeX * s, top, gauge, percent, s, under, template: true);

            // Retail sets the values a pixel tighter than fontshp's advances (#734: "00" 8 px apart, not 9).
            string text = value.ToString(CultureInfo.InvariantCulture);
            float left = x + (ValueRight - font.MeasureWidth(text) - ValueTracking * text.Length) * s;
            renderer.DrawText(font, text, left, top + ValueDy * s, s, tracking: ValueTracking);
        }
    }
}
