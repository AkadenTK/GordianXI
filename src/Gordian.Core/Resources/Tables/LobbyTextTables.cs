// src/Gordian.Core/Resources/Tables/LobbyTextTables.cs
using System;
using System.Collections.Generic;
using System.IO;
using Gordian.Core.Diagnostics;

namespace Gordian.Core.Resources.Tables
{
    /// <summary>
    /// The lobby's own text, read from the retail DATs (nothing is copied into the client):
    /// <list type="bullet">
    /// <item>ROM/165/71 (<c>XISTRING</c>, English): lobby status lines ("Acquiring character list."), the help bar's
    /// lines for each button, prompts ("The data will be lost forever. Proceed?") and the nation descriptions. The
    /// Japanese set is ROM/165/55; ROM/97/36 is an older English snapshot of the same table (XiPackets lobby/Protocol.md
    /// names ROM/97/36 as the lobby status messages).</item>
    /// <item>ROM/165/70 (<c>d_msg</c>, English): the lobby error messages, shown for S2C 0x04 codes plus 3000.</item>
    /// <item>ROM/97/36 for the Config window's help lines (rows 244-257 and 270, #554): ROM/165/71 has no rows for that
    /// window, though it is the newer table for the others.</item>
    /// </list>
    /// Indices were read from the retail files (2026-10-04); see docs/design/character-lobby.md.
    /// </summary>
    public sealed class LobbyTextTables
    {
        public static readonly string StatusTablePath = Path.Combine("ROM", "165", "71.DAT");
        public static readonly string ErrorTablePath = Path.Combine("ROM", "165", "70.DAT");
        public static readonly string OptionsTablePath = Path.Combine("ROM", "97", "36.DAT");

        // ROM/165/71 rows.
        public const int AcquiringPlayerData = 6;
        public const int AcquiringServerData = 7;
        public const int AcquiringCharacterList = 8;
        public const int NotifyingLobbyOfChoice = 10;
        public const int RegisteringCharacter = 22;
        public const int CheckingNameAndWorldPass = 23;
        public const int CheckingName = 24;
        public const int DeletingFromLobby = 28;
        /// <summary>The nation title and description pairs: San d'Oria 29/30, Bastok 40/41, Windurst 51/52.</summary>
        public const int SandoriaTitle = 29, BastokTitle = 40, WindurstTitle = 51;
        public const int HelpSelectCharacterMenu = 99;
        public const int HelpCreateCharacterMenu = 100;
        public const int HelpDeleteCharacterMenu = 101;
        public const int HelpBack = 102;
        public const int HelpSelectCharacterToPlay = 104;
        public const int HelpSelectCharacterToDelete = 105;
        public const int HelpChooseRace = 106;
        public const int HelpChooseFace = 107;
        public const int HelpChooseHair = 108;
        public const int HelpChooseSize = 109;
        public const int HelpChooseJob = 110;
        public const int HelpWorldPass = 111;
        public const int HelpChooseNation = 112;
        public const int NeedRenameLine1 = 139, NeedRenameLine2 = 140;
        /// <summary>The licence page's text (six lines; shown in ptc8lice before the title menu).</summary>
        public const int LicenceNotice = 158;
        public const int DeleteConfirm = 172;
        public const int RegisterAndBeginLine1 = 173, RegisterAndBeginLine2 = 174;
        public const int NotifyingLobbyOfSelections = 194;
        public const int CannotCreateMoreCharacters = 196;
        public const int NeedRename = 216;
        public const int DeleteCancelHint = 229;

        // ROM/97/36 rows: the Config window's help lines (read 2026-12-08). Gamepad Settings has none.
        public const int HelpConfigMenu = 244;
        public const int HelpVolume = 245;
        public const int HelpLogoutToTitle = 246, HelpLogoutToCharacterSelect = 247;
        public const int HelpBackgroundAspect = 248;
        /// <summary>The Title Music help lines: Latest 251, songs 1-5 252-256, Random 257; song 6 is <see cref="HelpTitleMusicSong6"/>.</summary>
        public const int HelpTitleMusicLatest = 251, HelpTitleMusicRandom = 257, HelpTitleMusicSong6 = 270;

        // ROM/165/70 rows.
        public const int ErrorCodeLine = 1;
        public const int ErrorNameTooShort = 7;

        /// <summary>
        /// ROM/165/70 row of each server error code (the client's code + 3000), for the codes LandSandBoat sends and a
        /// few the client raises itself; matched by text against XiPackets lobby/Protocol.md's message list.
        /// The table does not hold every code (3117 has no row), so this is not a formula.
        /// </summary>
        private static readonly Dictionary<int, int> ErrorRows = new()
        {
            [100] = 2, [101] = 3, [102] = 4, [103] = 5, [109] = 6, [110] = 7, [113] = 10, [115] = 12,
            [201] = 17, [202] = 18, [203] = 19, [208] = 22, [206] = 23,
            [301] = 27, [302] = 28, [303] = 29, [304] = 30, [305] = 31, [307] = 33, [308] = 34, [309] = 35,
            [312] = 38, [313] = 39, [314] = 40, [318] = 44, [321] = 47, [322] = 48, [327] = 52,
            [330] = 54, [331] = 55, [332] = 56, [335] = 58,
        };

        private readonly XiStringTable? _status;
        private readonly DMsgStringTable? _errors;
        private readonly XiStringTable? _options;

        public LobbyTextTables(XiStringTable? status, DMsgStringTable? errors, XiStringTable? options = null)
        {
            _status = status;
            _errors = errors;
            _options = options;
        }

        /// <summary>Reads the three tables through <paramref name="loadDat"/> (a game-relative path to bytes).</summary>
        public static LobbyTextTables Load(Func<string, byte[]?> loadDat)
        {
            ArgumentNullException.ThrowIfNull(loadDat);
            XiStringTable? status = null;
            DMsgStringTable? errors = null;
            XiStringTable? options = null;
            try { if (loadDat(StatusTablePath) is { } s) status = XiStringTable.Parse(s); } catch { }
            try { if (loadDat(ErrorTablePath) is { } e) errors = DMsgStringTable.Parse(e); } catch { }
            try { if (loadDat(OptionsTablePath) is { } o) options = XiStringTable.Parse(o); }
            catch (Exception ex)
            {
                GordianLog.Warn(LogCategories.Lobby, $"Lobby text: {OptionsTablePath} could not be read ({ex.Message}); the Config window has no help lines.");
            }
            return new LobbyTextTables(status, errors, options);
        }

        public bool HasStatusText => _status != null;

        /// <summary>A ROM/165/71 line, or an empty string when the table is missing.</summary>
        public string Status(int index) => _status?[index] ?? string.Empty;

        /// <summary>A ROM/97/36 line (the Config window's help), or an empty string when the table is missing.</summary>
        public string Option(int index) => _options?[index] ?? string.Empty;

        /// <summary>A ROM/165/70 row, or an empty string when the table is missing.</summary>
        public string ErrorRow(int row) =>
            _errors != null && (uint)row < (uint)_errors.Count ? _errors.Records[row].PrimaryText : string.Empty;

        /// <summary>
        /// The lines retail shows for a lobby error: the message for the code (when the table has one) and the
        /// "Error code: FFXI-%04d" line. <paramref name="code"/> is the server's code (0x04 <c>err_code</c>).
        /// </summary>
        public IReadOnlyList<string> ErrorLines(int code)
        {
            var lines = new List<string>();
            if (ErrorRows.TryGetValue(code, out int row) && ErrorRow(row) is { Length: > 0 } message)
            {
                lines.AddRange(message.Split('\n'));
            }
            string codeLine = ErrorRow(ErrorCodeLine);
            int shown = code + 3000;
            lines.Add(codeLine.Contains("%04d", StringComparison.Ordinal) ? codeLine.Replace("%04d", shown.ToString("D4")) : $"Error code: FFXI-{shown:D4}");
            return lines;
        }
    }
}
