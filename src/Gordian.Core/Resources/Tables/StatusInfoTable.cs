// src/Gordian.Core/Resources/Tables/StatusInfoTable.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Gordian.Core.Diagnostics;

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
    /// stored with every byte's bits rotated one place; decoded, a record holds a status id (u16 at 0), a flags byte at 2
    /// whose high bit marks an effect the player can cancel, and the help line from 0x2C, NUL-terminated. Records are read
    /// by their place in the file, as the icons are: three hold another id at 0 (233 Auto-Regen holds 248, 234 Auto-Refresh
    /// 249, 613 Mumor's Radiance 614) while their help lines are their own ("An ability is restoring your HP.").
    /// <para>
    /// The rotation's direction is read from the stored bytes: the bit counts of bytes 2 and 12 less that of byte 11,
    /// modulo 5, is 0 for a record rotated right (decode by rotating left one place) and 1 for one rotated left. A record
    /// with any other value is left out.
    /// </para>
    /// Derived from the retail data (2026-12-13, #952): all 640 records of both copies give 0 or 1 and decode to a
    /// printable help line, and the lines match retail's help bar for the 15 effects the
    /// maintainer captured on local LandSandBoat (2026-12-08, Southern San d'Oria). The cancel bit matches retail too:
    /// Confirm on Shell cancelled it, on Slow did nothing.
    /// </summary>
    public sealed class StatusInfoTable
    {
        /// <summary>The file the table is read from.</summary>
        public static readonly string RelativePath = Path.Combine("ROM", "119", "57.DAT");

        /// <summary>Bytes per status record (the icon follows the text at 0x280).</summary>
        public const int RecordSize = 0x1800;

        /// <summary>The stored-rotated header at the start of each record.</summary>
        public const int HeaderSize = 0x280;

        private const int FlagsOffset = 2, DescriptionOffset = 0x2C;
        private const byte CanCancelFlag = 0x80;

        private readonly StatusInfo?[] _entries;

        private StatusInfoTable(StatusInfo?[] entries)
        {
            _entries = entries;
        }

        /// <summary>Status records in the file.</summary>
        public int Count => _entries.Length;

        /// <summary>The entry for <paramref name="statusId"/>, or null when the file has none for it.</summary>
        public StatusInfo? this[int statusId] => (uint)statusId < (uint)_entries.Length ? _entries[statusId] : null;

        /// <summary>Reads the table through <paramref name="load"/> (a relative DAT path to its bytes); null when the file is missing.</summary>
        public static StatusInfoTable? Load(Func<string, byte[]?> load)
        {
            ArgumentNullException.ThrowIfNull(load);
            var table = load(RelativePath) is { } bytes ? Parse(bytes) : null;
            if (table == null) GordianLog.Warn(LogCategories.Res, $"Status resource {RelativePath} not found; selected status icons show no help.");
            return table;
        }

        /// <summary>Reads every whole record of <paramref name="file"/>; null when it holds none.</summary>
        public static StatusInfoTable? Parse(ReadOnlySpan<byte> file)
        {
            int count = file.Length / RecordSize;
            if (count == 0) return null;
            var entries = new StatusInfo?[count];
            Span<byte> header = stackalloc byte[HeaderSize];
            int skipped = 0;
            for (int id = 0; id < count; id++)
            {
                var stored = file.Slice(id * RecordSize, HeaderSize);
                if (!TryDecodeHeader(stored, header))
                {
                    skipped++;
                    continue;
                }
                string description = DMsgStringTable.DecodeTextWithGlyphs(header.Slice(DescriptionOffset));
                entries[id] = new StatusInfo(description, (header[FlagsOffset] & CanCancelFlag) != 0);
            }
            if (skipped > 0) GordianLog.Warn(LogCategories.Res, $"Status resource: {skipped} of {count} records have an unknown rotation; those effects show no help.");
            return new StatusInfoTable(entries);
        }

        /// <summary>Undoes a record header's one-place bit rotation into <paramref name="decoded"/>; false for an unknown direction.</summary>
        private static bool TryDecodeHeader(ReadOnlySpan<byte> stored, Span<byte> decoded)
        {
            int key = BitOperations.PopCount(stored[2]) - BitOperations.PopCount(stored[11]) + BitOperations.PopCount(stored[12]);
            bool rotateLeft;
            switch ((key % 5 + 5) % 5)
            {
                case 0: rotateLeft = true; break;
                case 1: rotateLeft = false; break;
                default: return false;
            }
            for (int i = 0; i < stored.Length; i++)
            {
                byte b = stored[i];
                decoded[i] = rotateLeft ? (byte)(b << 1 | b >> 7) : (byte)(b >> 1 | b << 7);
            }
            return true;
        }
    }
}
