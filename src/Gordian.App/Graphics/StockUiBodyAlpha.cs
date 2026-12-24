// src/Gordian.App/Graphics/StockUiBodyAlpha.cs
using System;
using Gordian.Core.Resources.Ui;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// How see-through a Treasure Pool window's background is drawn (#1542): retail draws the DAT's 0x40 -> 0x7F alpha gradient
    /// half again as strong, so it is solid from a third of the way down, and a window without the cursor 0x30 fainter. Read
    /// from the share of the scene that shows through each row of the list, retail client under Ashita on local LSB (West
    /// Ronfaure, 2026-12-22, UI 1:1): with the cursor 21% at y 7, 13% at 31, 3% at 55 and none from 61; without it (Cast Lot /
    /// Pass open, or the cursor on Done) 58%, 50%, 40% and none from 157. The two stay 37 points apart until the first is solid.
    /// </summary>
    public readonly record struct StockUiBodyAlpha(float Scale, int Less)
    {
        /// <summary>The window that has the cursor.</summary>
        public static readonly StockUiBodyAlpha Active = new(1.5f, 0);

        /// <summary>A window left open without the cursor.</summary>
        public static readonly StockUiBodyAlpha Inactive = new(1.5f, 0x30);

        /// <summary>
        /// A background corner with its alpha changed. The result may pass 0x80 (solid): the shader caps it per pixel, which is
        /// what makes the gradient reach solid before the window's bottom.
        /// </summary>
        public UiColor Apply(UiColor c) => c with { A = (byte)Math.Clamp((int)MathF.Round(c.A * Scale) - Less, 0, 255) };
    }
}
