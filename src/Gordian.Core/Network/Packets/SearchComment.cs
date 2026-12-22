// src/Gordian.Core/Network/Packets/SearchComment.cs
using System;
using System.Collections.Generic;
using System.Linq;
using Gordian.Core.Resources;

namespace Gordian.Core.Network.Packets
{
    /// <summary>One line of a search comment as the log prints it: each phrase in <paramref name="Text"/> between braces, with its span in <paramref name="Phrases"/>.</summary>
    public readonly record struct SearchCommentLine(string Text, IReadOnlyList<ChatPhraseSpan> Phrases);

    /// <summary>
    /// A character's own search comment: three lines of up to 40 bytes, an auto-translate phrase counting six. On the wire
    /// (C2S 0x0E0 and the search server's answer) each line is padded with spaces to 40 and three more spaces follow, so the
    /// text is 123 bytes; a comment with nothing in it is all zeros (retail client on local LSB, 2026-12-21, #1494).
    /// Protocol specification referenced from LandSandBoat (https://github.com/LandSandBoat/server), src/map/packets/c2s/0x0e0_set_usermsg.h.
    /// </summary>
    public sealed class SearchComment
    {
        public const int LineCount = 3, LineLength = 40;

        /// <summary>The bytes a comment takes on the wire: the three lines and three spaces.</summary>
        public const int WireLength = LineCount * LineLength + 3;

        /// <summary>What an auto-translate phrase counts towards <see cref="LineLength"/>: its bytes on the wire.</summary>
        public const int PhraseLength = ChatText.PhraseBytes;

        private static readonly ChatText EmptyLine = new(string.Empty);

        /// <summary>No comment.</summary>
        public static readonly SearchComment Empty = new();

        /// <summary>A comment of up to <see cref="LineCount"/> lines; the rest are empty.</summary>
        public SearchComment(params ChatText[] lines)
        {
            ArgumentNullException.ThrowIfNull(lines);
            if (lines.Length > LineCount) throw new ArgumentException($"A search comment has {LineCount} lines.", nameof(lines));
            var all = new ChatText[LineCount];
            for (int i = 0; i < LineCount; i++) all[i] = i < lines.Length ? lines[i] : EmptyLine;
            Lines = Array.AsReadOnly(all);
        }

        /// <summary>The three lines.</summary>
        public IReadOnlyList<ChatText> Lines { get; }

        /// <summary>Whether every line is empty.</summary>
        public bool IsEmpty => Lines.All(line => line.Text.Length == 0);

        /// <summary>This comment with line <paramref name="index"/> (0-2) replaced.</summary>
        public SearchComment WithLine(int index, ChatText line)
        {
            ArgumentNullException.ThrowIfNull(line);
            var lines = Lines.ToArray();
            lines[index] = line;
            return new SearchComment(lines);
        }

        /// <summary>
        /// Writes the comment's <see cref="WireLength"/> bytes; an empty one writes zeros. Throws when a line takes more than
        /// <see cref="LineLength"/> bytes.
        /// </summary>
        public void Encode(Span<byte> destination)
        {
            destination = destination.Slice(0, WireLength);
            destination.Clear();
            if (IsEmpty) return;
            destination.Fill((byte)' ');
            for (int i = 0; i < LineCount; i++) Lines[i].Encode(destination.Slice(i * LineLength, LineLength));
        }

        /// <summary>
        /// The lines of a comment's wire text that hold something, without their padding (retail prints an empty middle line
        /// as nothing, #1494).
        /// </summary>
        public static IReadOnlyList<SearchCommentLine> ReadLines(ReadOnlySpan<byte> wire, AutoTranslateCatalog catalog)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            var lines = new List<SearchCommentLine>(LineCount);
            for (int i = 0; i < LineCount && i * LineLength < wire.Length; i++)
            {
                var slot = wire.Slice(i * LineLength);
                if (slot.Length > LineLength) slot = slot.Slice(0, LineLength);
                var phrases = new List<ChatPhraseSpan>();
                string text = ChatText.Decode(slot, catalog, phrases).TrimEnd();
                if (text.Length > 0) lines.Add(new SearchCommentLine(text, phrases));
            }
            return lines;
        }
    }
}
