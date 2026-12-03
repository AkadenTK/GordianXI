// src/Gordian.Core/Resources/Tables/MenuNoticeTable.cs
using System;
using System.IO;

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

        /// <summary>Reads the table through <paramref name="loadDat"/> (a game-relative path to bytes); null when it is missing or not an <c>XISTRING</c> table.</summary>
        public static XiStringTable? Load(Func<string, byte[]?> loadDat)
        {
            ArgumentNullException.ThrowIfNull(loadDat);
            try { return loadDat(TablePath) is { } bytes ? XiStringTable.Parse(bytes) : null; }
            catch { return null; }
        }
    }
}
