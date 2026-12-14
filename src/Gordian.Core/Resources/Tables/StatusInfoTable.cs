// src/Gordian.Core/Resources/Tables/StatusInfoTable.cs
using System;
using System.Collections.Generic;
using Gordian.Core.Diagnostics;
using Gordian.Core.Resources.Ui;

namespace Gordian.Core.Resources.Tables
{
    /// <summary>One status effect's entry in the status resource DAT: its help line and whether the player may cancel it.</summary>
    /// <param name="Description">The one-line effect retail's help bar shows for a selected status icon ("Defense is enhanced.").</param>
    /// <param name="CanCancel">
    /// Whether Confirm on the icon cancels it: set on the beneficial effects retail lets you remove (Protect, Shell, Haste),
    /// clear on the detrimental ones and on effects retail keeps (songs, rolls, Food, Signet, Level Sync).
    /// </param>
    public readonly record struct StatusInfo(string Description, bool CanCancel);

    /// <summary>
    /// The text half of the status resource DAT (file id 87, <c>ROM/119/57</c>; <c>ROM/287/81</c> is a copy), whose 640
    /// 0x1800-byte records also carry the status icons (<c>StatusIconLibrary</c>). Each record's first 0x280 bytes are
    /// scrambled with the spell and command records' rotation (<see cref="SpellCommandTables.Unscramble"/>, which leaves
    /// bytes 2, 11 and 12 as stored); unscrambled, a record holds a status id (u16 at 0) and the help line from 0x2C,
    /// NUL-terminated. Stored byte 2 is 0x01 on an effect the player can cancel and 0 otherwise (it is also what selects
    /// the record's rotation). Records are read by their place in the file, as the icons are: three hold another id at 0
    /// (233 Auto-Regen holds 248, 234 Auto-Refresh 249, 613 Mumor's Radiance 614) while their help lines are their own
    /// ("An ability is restoring your HP.").
    /// <para>
    /// Derived from the retail data (2026-12-13, #952): all 640 records of both copies decode to a printable help line, and
    /// the lines match retail's help bar for the 15 effects the maintainer captured on local LandSandBoat (2026-12-08,
    /// Southern San d'Oria). The cancel bit matches retail too: Confirm on Shell cancelled it, on Slow did nothing.
    /// </para>
    /// </summary>
    public sealed class StatusInfoTable
    {
        /// <summary>Bytes per status record, shared with the icons.</summary>
        public const int RecordSize = StatusIconLibrary.RecordSize;

        /// <summary>The scrambled text header at the start of each record; the icon follows it.</summary>
        public const int HeaderSize = StatusIconLibrary.IconOffset;

        private const int FlagsOffset = 2, DescriptionOffset = 0x2C;
        private const byte CanCancelFlag = 0x01;

        private readonly StatusInfo?[] _entries;

        private StatusInfoTable(StatusInfo?[] entries)
        {
            _entries = entries;
        }

        /// <summary>Status records in the file.</summary>
        public int Count => _entries.Length;

        /// <summary>The entry for <paramref name="statusId"/>, or null when the file has none for it.</summary>
        public StatusInfo? this[int statusId] => (uint)statusId < (uint)_entries.Length ? _entries[statusId] : null;

        /// <summary>
        /// Reads the table from file id 87, the file <see cref="StatusIconLibrary"/> reads the icons from, through
        /// <paramref name="loadByFileId"/>; null when the file is missing.
        /// </summary>
        public static StatusInfoTable? Load(Func<int, byte[]?> loadByFileId)
        {
            ArgumentNullException.ThrowIfNull(loadByFileId);
            var table = loadByFileId(StatusIconLibrary.FileId) is { } bytes ? Parse(bytes) : null;
            if (table == null) GordianLog.Warn(LogCategories.Res, $"Status resource (file id {StatusIconLibrary.FileId}) not found; selected status icons show no help.");
            return table;
        }

        /// <summary>Reads every whole record of <paramref name="file"/>; null when it holds none.</summary>
        public static StatusInfoTable? Parse(ReadOnlySpan<byte> file)
        {
            int count = file.Length / RecordSize;
            if (count == 0) return null;
            var entries = new StatusInfo?[count];
            Span<byte> header = stackalloc byte[HeaderSize];
            for (int id = 0; id < count; id++)
            {
                file.Slice(id * RecordSize, HeaderSize).CopyTo(header);
                SpellCommandTables.Unscramble(header);
                string description = DMsgStringTable.DecodeTextWithGlyphs(header.Slice(DescriptionOffset));
                entries[id] = new StatusInfo(description, (header[FlagsOffset] & CanCancelFlag) != 0);
            }
            return new StatusInfoTable(entries);
        }
    }
}
