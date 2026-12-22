// src/Gordian.App/Graphics/StockUiCommentWindow.cs
using System;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Ui;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// The search comment box (<c>comment</c>, 366 x 56; #490): the comment type's ball before the first line and the three
    /// lines under each other, the one being typed with its caret, scrolled to keep it in view. Places and widths from the
    /// retail client on local LSB at UI 1:1 (2026-12-21, #1494), which adds the text to the window with no dark outline.
    /// </summary>
    internal static class StockUiCommentWindow
    {
        private const float DotX = 8, DotY = 8, DotSize = 6;
        private const float TextX = 20, TextY = 4;

        /// <summary>The line being typed scrolls past this: retail shows 37 digits (333 px) and not 38 (342 px).</summary>
        private const float TypedWidth = 335;

        /// <summary>A line not being typed is cut with "..." past this: retail cut 35 digits and an "i" (320 px) back to the digits (315 px).</summary>
        private const float IdleWidth = 318;

        public static void Draw(StockUiRenderer renderer, UiResourceLibrary library, UiFont font, StockUiLogFont? logFont, StockUiOpenMenu menu,
            StockUiPlacement placement, long timestamp)
        {
            if (menu.Comment is not { } comment) return;
            float s = placement.Scale;
            var dot = StockUiSearch.CommentDotOf(menu.CommentGenre);
            renderer.DrawTextureRect("colorbal", dot.X, dot.Y, 14, 14, placement.X + DotX * s, placement.Y + DotY * s, DotSize * s, DotSize * s, StockUiMenuWindow.White);
            float x = placement.X + TextX * s;
            for (int i = 0; i < SearchComment.LineCount; i++)
            {
                float y = placement.Y + (TextY + i * StockUiLogFont.CellHeight) * s;
                if (i != menu.CommentLine || menu.SocialField is not { IsOpen: true } field)
                {
                    StockUiMacroWindow.DrawPhraseLine(renderer, library, font, logFont, Cut(comment.Lines[i], font, logFont), x, y, s, UiBlendMode.Add);
                    continue;
                }
                renderer.SetClip(x, y, (menu.Menu.Frame.Width - TextX) * s, StockUiLogFont.CellHeight * s); // a scrolled line starts left of its room
                StockUiTextFieldView.Draw(renderer, font, logFont, field, x, y, s, timestamp, TypedWidth, UiBlendMode.Add);
                renderer.ClearClip();
                if (logFont != null && field.View.Completion.IsOpen)
                {
                    StockUiChatWindow.DrawCompletion(renderer, library, logFont, field.View.Completion, StockUiTextFieldView.PreviewX(logFont, field, x, s, TypedWidth),
                        placement.Y, placement.X + menu.Menu.Frame.Width * s, s, placement.Y + menu.Menu.Frame.Height * s);
                }
            }
        }

        /// <summary>A line as it shows while another is typed: cut with "..." when it is wider than <see cref="IdleWidth"/>.</summary>
        private static ChatText Cut(ChatText line, UiFont font, StockUiLogFont? logFont)
        {
            Func<string, float> measure = logFont != null ? t => logFont.MeasureWidth(t) : t => font.MeasureWidth(t);
            int kept = StockUiTextLayout.CutLength(line.Text, IdleWidth, measure);
            if (kept == line.Text.Length) return line;
            var start = line.Slice(0, kept);
            return new ChatText(start.Text + "...", start.Phrases);
        }
    }
}
