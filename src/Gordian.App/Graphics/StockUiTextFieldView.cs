// src/Gordian.App/Graphics/StockUiTextFieldView.cs
using System;
using System.Diagnostics;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Ui;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// Draws a <see cref="StockUiTextField"/> being typed in (#400): its text scrolled to keep the caret in view and the
    /// blinking caret. The one drawing the macro editor and an equipment set's Change Name share.
    /// </summary>
    public static class StockUiTextFieldView
    {
        private const double CaretBlinkSeconds = 0.5;
        private static readonly UiColor White = new(0x80, 0x80, 0x80, 0x80);

        /// <summary>
        /// Draws the field's text with its left edge at <paramref name="x"/> and its top at <paramref name="y"/> (screen pixels,
        /// <paramref name="scale"/> the UI scale); <paramref name="maxWidth"/> is the room in authored pixels, past which the
        /// text scrolls left so the caret stays in view. <paramref name="blend"/> Add draws the text without its dark outline.
        /// </summary>
        public static void Draw(StockUiRenderer renderer, UiFont font, StockUiLogFont? logFont, StockUiTextField field, float x, float y, float scale,
            long timestamp, float maxWidth = float.MaxValue, UiBlendMode blend = UiBlendMode.Alpha)
        {
            var view = field.View;
            string text = view.Text;
            int caret = Math.Clamp(view.Caret, 0, text.Length);
            var (start, end) = Scroll(field, view, maxWidth, logFont != null ? logFont.GetAdvance : c => font.GetAdvance(c));
            if (logFont != null && (view.Phrases.Count > 0 || view.PreviewLength > 0)) DrawRich(renderer, logFont, view, start, end, x, y, scale, blend);
            else DrawLine(renderer, font, logFont, text[start..end], x, y, scale, blend);
            bool on = (timestamp / (long)(Stopwatch.Frequency * CaretBlinkSeconds)) % 2 == 0;
            if (on && caret >= start)
            {
                var before = text.AsSpan(start, caret - start);
                float caretX = logFont != null ? logFont.MeasureWidth(before) : font.MeasureWidth(before);
                float height = logFont != null ? StockUiLogFont.CellHeight - 2 : font.LineHeight;
                renderer.DrawTextureRect("colorbal", 7, 23, 1, 1, x + caretX * scale, y + 1 * scale, 1 * scale, height * scale, White);
            }
        }

        /// <summary>
        /// The characters of the field that show in <paramref name="maxWidth"/>, the caret or the whole completed phrase among
        /// them. The line stays where it had scrolled to until the caret leaves it, and only whole characters show (retail's
        /// search comment box, local LSB 2026-12-21, #1494: 40 digits show from the 4th, still after five Lefts, and from the
        /// first again once the caret is there).
        /// </summary>
        private static (int Start, int End) Scroll(StockUiTextField field, StockUiChatInput.LineView view, float maxWidth, Func<char, float> advance)
        {
            int kept = view.PreviewLength > 0 ? Math.Max(view.Caret, view.PreviewStart + view.PreviewLength) : view.Caret;
            var range = StockUiChatWindow.VisibleRange(advance, view.Text, Math.Clamp(kept, 0, view.Text.Length), maxWidth, field.FirstShown);
            field.FirstShown = range.Start;
            return range;
        }

        /// <summary>
        /// The x of the completed word on screen, with the text scrolled as <see cref="Draw"/> scrolls it (the auto-translate
        /// menu's anchor; #388).
        /// </summary>
        public static float PreviewX(StockUiLogFont logFont, StockUiTextField field, float x, float scale, float maxWidth = float.MaxValue)
        {
            var view = field.View;
            var (start, end) = Scroll(field, view, maxWidth, logFont.GetAdvance);
            return x + logFont.MeasureWidth(view.Text.AsSpan(start, Math.Clamp(view.PreviewStart, start, end) - start)) * scale;
        }

        /// <summary>
        /// A macro line being typed (#388): the chosen auto-translate phrases in pale blue with no markers, as retail's macro
        /// editor draws a line under edit (the maintainer's retail capture <c>388-macro-phrase-editing.png</c>, 2026-12-09:
        /// "/ma Stone &lt;t&gt;" with "Stone" blue), the menu's highlighted row in green where the word it completes was typed
        /// (the chat input line's colours, <see cref="StockUiChatWindow.InputPhraseColor"/>).
        /// </summary>
        private static void DrawRich(StockUiRenderer renderer, StockUiLogFont logFont, StockUiChatInput.LineView view, int start, int end,
            float x, float y, float scale, UiBlendMode blend)
        {
            string text = view.Text;
            for (int i = start; i < end;)
            {
                UiColor color = White;
                int next = end;
                if (view.PreviewLength > 0 && i >= view.PreviewStart && i < view.PreviewStart + view.PreviewLength)
                    (color, next) = (StockUiChatWindow.InputPreviewColor, view.PreviewStart + view.PreviewLength);
                else
                {
                    if (view.PreviewLength > 0 && view.PreviewStart > i) next = Math.Min(next, view.PreviewStart);
                    foreach (var phrase in view.Phrases)
                    {
                        if (i >= phrase.Start && i < phrase.Start + phrase.Length) { (color, next) = (StockUiChatWindow.InputPhraseColor, phrase.Start + phrase.Length); break; }
                        if (phrase.Start > i) next = Math.Min(next, phrase.Start);
                    }
                }
                next = Math.Min(next, end);
                x = logFont.Draw(renderer, text.AsSpan(i, next - i), x, y, scale, color, blend: blend);
                i = next;
            }
        }

        private static void DrawLine(StockUiRenderer renderer, UiFont font, StockUiLogFont? logFont, string text, float x, float y, float scale, UiBlendMode blend)
        {
            if (text.Length == 0) return;
            if (logFont != null) logFont.Draw(renderer, text, x, y, scale, White, blend: blend);
            else renderer.DrawText(font, text, x, y + 2 * scale, scale);
        }
    }
}
