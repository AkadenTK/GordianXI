// src/Gordian.Engine/Ui/RetailUserSettings.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Gordian.Core.Diagnostics;

namespace Gordian.Engine.Ui
{
    /// <summary>A character folder under the retail client's <c>USER</c> directory.</summary>
    public sealed record RetailUserFolder(string Name, string Path, DateTime LastModifiedUtc, bool HasConfig);

    /// <summary>
    /// The parts of a retail <c>cnf.dat</c> GordianXI can import: the Font Colors table and the Log page's routing.
    /// Layout and evidence: docs/ui/retail-user-files.md (our reading of the retail files; no public reference
    /// documents them).
    /// </summary>
    public sealed class RetailCnf
    {
        /// <summary>Size of every cnf.dat seen (15 files on the maintainer's install, 2026-09 / 10).</summary>
        public const int ExpectedSize = 744;

        /// <summary>
        /// The Log page's lists: Window 1's chat word at 0x290 and its other word at 0x294, Window 2's at 0x298 / 0x29C.
        /// The two windows are independent (a type can be on in both or neither).
        /// </summary>
        public const int LogWindow1Offset = 0x290, LogWindow2Offset = 0x298;

        public RetailCnf(IReadOnlyDictionary<StockUiFontColorId, StockUiRgb> fontColors, LogWords? window1, LogWords? window2)
        {
            FontColors = fontColors;
            Window1 = window1;
            Window2 = window2;
        }

        public IReadOnlyDictionary<StockUiFontColorId, StockUiRgb> FontColors { get; }

        /// <summary>One window's two Log page words: the chat rows and the other (For Self, For Others, System) rows.</summary>
        public readonly record struct LogWords(uint Chat, uint Other);

        /// <summary>Window 1's and Window 2's words, when the file has them.</summary>
        public LogWords? Window1 { get; }
        public LogWords? Window2 { get; }

        /// <summary>
        /// The chat word's bits, in order (retail client on local LSB, 2026-12-12, #1146: rows toggled one or a few at a
        /// time and the file read after each zone change). Bit 5 is never shown on the page (set in every file seen).
        /// </summary>
        private static readonly ChatLogType?[] ChatBits =
        {
            ChatLogType.Say, ChatLogType.Tell, ChatLogType.Party, ChatLogType.Linkshell, ChatLogType.Linkshell2, null,
            ChatLogType.Unity, ChatLogType.Emote, ChatLogType.Message, ChatLogType.NpcConversation, ChatLogType.Shout, ChatLogType.Yell,
            ChatLogType.AssistJ, ChatLogType.AssistE,
        };

        /// <summary>
        /// The other word's bits (the same session): bit 0 unused, For Self 1-6 and For Others 7-12 in the page's order,
        /// standard battle messages 13, calls for help 14, basic system messages 15. Confirmed one by one: the first and
        /// last For Self rows, the first For Others row, calls for help and basic system messages; the rest by order.
        /// </summary>
        private static readonly ChatLogType?[] OtherBits =
        {
            null,
            ChatLogType.SelfRecover, ChatLogType.SelfLose, ChatLogType.SelfBeneficial, ChatLogType.SelfDetrimental, ChatLogType.SelfResist, ChatLogType.SelfEvade,
            ChatLogType.OthersRecover, ChatLogType.OthersLose, ChatLogType.OthersBeneficial, ChatLogType.OthersDetrimental, ChatLogType.OthersResist, ChatLogType.OthersEvade,
            ChatLogType.StandardBattle, ChatLogType.CallsForHelp, ChatLogType.BasicSystem,
        };

        /// <summary>Window 1's types as GordianXI's <see cref="StockUiSettingKey.LogWindow1Types"/> mask, or null when the file has no lists.</summary>
        public uint? LogWindow1Types => Window1 is { } words ? ToMask(words) : null;

        /// <summary>Window 2's types as GordianXI's <see cref="StockUiSettingKey.LogWindow2Types"/> mask, or null when the file has no lists.</summary>
        public uint? LogWindow2Types => Window2 is { } words ? ToMask(words) : null;

        private static uint ToMask(LogWords words)
        {
            uint mask = 0;
            for (int i = 0; i < ChatBits.Length; i++) if (ChatBits[i] is { } type && (words.Chat & (1u << i)) != 0) mask |= StockUiChatLog.Bit(type);
            for (int i = 0; i < OtherBits.Length; i++) if (OtherBits[i] is { } type && (words.Other & (1u << i)) != 0) mask |= StockUiChatLog.Bit(type);
            return mask;
        }

        /// <summary>Decodes the importable parts of a cnf.dat; fields past the end of a short file are left out.</summary>
        public static RetailCnf Parse(ReadOnlySpan<byte> cnf)
        {
            var colors = StockUiFontColors.ReadCnf(cnf);
            LogWords? window1 = null, window2 = null;
            if (cnf.Length >= LogWindow2Offset + 8)
            {
                window1 = ReadWords(cnf, LogWindow1Offset);
                window2 = ReadWords(cnf, LogWindow2Offset);
            }
            return new RetailCnf(colors, window1, window2);
        }

        private static LogWords ReadWords(ReadOnlySpan<byte> cnf, int offset) => new(
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(cnf.Slice(offset, 4)),
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(cnf.Slice(offset + 4, 4)));
    }

    /// <summary>
    /// Reads the retail client's per-character settings from <c>FINAL FANTASY XI/USER/&lt;id&gt;/</c> and imports what
    /// GordianXI understands into a character's <see cref="StockUiSettings"/> (#51). Read-only: the game folder is
    /// never written, and nothing is imported unless the player asks (<c>/importretail</c>); the import overwrites
    /// the imported settings.
    /// </summary>
    public static class RetailUserSettings
    {
        /// <summary>The retail folder and file names, in their exact case (the lookups are case-sensitive on Unix).</summary>
        public const string UserFolderName = "USER", ConfigFileName = "cnf.dat";

        public static string UserDirectory(string gameDirectory) => Path.Combine(gameDirectory, UserFolderName);

        /// <summary>
        /// The folder name retail uses for a character: what looks like its content id in lowercase hex without
        /// leading zeros (<c>167dc34</c>; LSB characters 1 and 2 have <c>1</c> and <c>2</c>). To confirm (#51).
        /// </summary>
        public static string FolderNameFor(uint characterId) => characterId.ToString("x", CultureInfo.InvariantCulture);

        /// <summary>Every character folder under USER, newest first.</summary>
        public static IReadOnlyList<RetailUserFolder> ListFolders(string gameDirectory)
        {
            var folders = new List<RetailUserFolder>();
            string user = UserDirectory(gameDirectory);
            if (!Directory.Exists(user)) return folders;
            try
            {
                foreach (string dir in Directory.EnumerateDirectories(user))
                {
                    string config = Path.Combine(dir, ConfigFileName);
                    bool has = File.Exists(config);
                    var modified = has ? File.GetLastWriteTimeUtc(config) : Directory.GetLastWriteTimeUtc(dir);
                    folders.Add(new RetailUserFolder(Path.GetFileName(dir), dir, modified, has));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                GordianLog.Warn(LogCategories.Ui, $"Could not list the retail USER folders in '{user}': {ex.Message}");
            }
            folders.Sort((a, b) => b.LastModifiedUtc.CompareTo(a.LastModifiedUtc));
            return folders;
        }

        /// <summary>Reads a character folder's cnf.dat, or null when it has none or it cannot be read.</summary>
        public static RetailCnf? ReadConfig(string folderPath)
        {
            string path = Path.Combine(folderPath, ConfigFileName);
            if (!File.Exists(path)) return null;
            try
            {
                return RetailCnf.Parse(File.ReadAllBytes(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                GordianLog.Warn(LogCategories.Ui, $"Could not read '{path}': {ex.Message}");
                return null;
            }
        }

        /// <summary>Overwrites the settings GordianXI can import (every Font Colors row in the file, the Log page's routing); returns what was set.</summary>
        public static IReadOnlyList<string> Apply(RetailCnf cnf, StockUiSettings settings)
        {
            var applied = new List<string>();
            int colors = 0;
            foreach (var (id, rgb) in cnf.FontColors)
            {
                settings.SetFontColor(id, rgb);
                colors++;
            }
            if (colors > 0) applied.Add($"{colors} font colors");
            if (cnf.LogWindow1Types is { } window1 && cnf.LogWindow2Types is { } window2)
            {
                settings.SetValue(StockUiSettingKey.LogWindow1Types, (int)window1);
                settings.SetValue(StockUiSettingKey.LogWindow2Types, (int)window2);
                applied.Add("log window routing");
            }
            return applied;
        }
    }
}
