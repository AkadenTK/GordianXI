// src/Gordian.Core/Resources/Tables/MenuNoticeTable.cs
using System;
using System.IO;
using Gordian.Core.Diagnostics;

namespace Gordian.Core.Resources.Tables
{
    /// <summary>
    /// The menus' notices and questions in ROM/165/73 (<c>XISTRING</c>, English, 82 rows; read 2026-12-03, #756): party
    /// and alliance invitations ("Accept %s's invitation?", 0), search results, map and region lines, and 20 "You offer to
    /// trade with %s.", the line retail prints when it asks a player to trade. Found by searching the DATs for that line
    /// after a retail capture (Ashita on LandSandBoat, 2026-12-03); no server packet carries it.
    /// </summary>
    public static class MenuNoticeTable
    {
        public static readonly string TablePath = Path.Combine("ROM", "165", "73.DAT");

        /// <summary>"You offer to trade with %s."</summary>
        public const int OfferToTrade = 20;

        /// <summary>
        /// Reads the table through <paramref name="loadDat"/> (a game-relative path to bytes); null when it is missing,
        /// unreadable or not an <c>XISTRING</c> table, logged once here: the menus then print their typed fallbacks.
        /// </summary>
        public static XiStringTable? Load(Func<string, byte[]?> loadDat)
        {
            ArgumentNullException.ThrowIfNull(loadDat);
            XiStringTable? table = null;
            try
            {
                if (loadDat(TablePath) is { } bytes) table = XiStringTable.Parse(bytes);
            }
            catch (Exception ex)
            {
                GordianLog.Warn(LogCategories.Res, $"Menu notices ({TablePath}) could not be read: {ex.Message}");
                return null;
            }
            if (table == null) GordianLog.Warn(LogCategories.Res, $"Menu notices ({TablePath}) not found or not an XISTRING table; the menus use their own texts.");
            return table;
        }
    }
}
