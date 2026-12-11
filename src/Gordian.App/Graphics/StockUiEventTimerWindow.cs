// src/Gordian.App/Graphics/StockUiEventTimerWindow.cs
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Ui;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// Draws the event timer window (<see cref="StockUiEventTimer"/>, #1035): the <c>eventtim</c> frame without its button
    /// (the DAT's gauge strip and digit, which retail does not draw for an event timer) and the time left in the menu font,
    /// white, centred on the window (retail on local LSB, 2026-12-10, the Rune Fencer quiz: "0:05" centred in the 128 x 24
    /// window at the top left). Retail opens and closes it with the windows' grow animation, which GordianXI does not draw for
    /// any window.
    /// </summary>
    public static class StockUiEventTimerWindow
    {
        /// <summary>The window's name in the menu DAT.</summary>
        public const string MenuName = StockUiEventTimer.MenuName;

        public static void Draw(StockUiRenderer renderer, UiFont font, UiMenuDefinition window, StockUiPlacement at, int frames)
        {
            float s = at.Scale;
            var frame = window.Frame;
            renderer.DrawMenu(window, at, includeButtons: false, opaqueBody: true);
            string text = StockUiEventTimer.Text(frames);
            float x = at.X + (frame.Width - font.MeasureWidth(text)) * 0.5f * s;
            float y = at.Y + (frame.Height - font.LineHeight) * 0.5f * s;
            renderer.DrawText(font, text, x, y, s);
        }
    }
}
