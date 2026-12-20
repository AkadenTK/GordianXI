// src/Gordian.Core/Resources/Tables/MenuNoticeTable.cs
using System;
using System.IO;
using System.Text;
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

        /// <summary>"%s's title: %s", printed by a check of another player (#1177).</summary>
        public const int CheckTitle = 51;

        /// <summary>"Delete character: %s?", the lobby's first deletion question (#1472).</summary>
        public const int DeleteCharacterQuestion = 41;

        /// <summary>"Your character will be deleted in %d seconds.", the lobby's deletion countdown (#1472).</summary>
        public const int DeleteCountdown = 55;

        /// <summary>A ROM/165/73 notice with its <c>%d</c> / <c>%s</c> filled in order, or <paramref name="fallback"/> filled when the table has none.</summary>
        public static string Printf(string? format, string fallback, params string[] values)
        {
            string text = format is { Length: > 0 } ? format : fallback;
            var filled = new StringBuilder(text.Length + 16);
            int next = 0;
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '%' && i + 1 < text.Length && text[i + 1] is 'd' or 's' && next < values.Length)
                {
                    filled.Append(values[next++]);
                    i++;
                }
                else filled.Append(text[i]);
            }
            return filled.ToString();
        }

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
