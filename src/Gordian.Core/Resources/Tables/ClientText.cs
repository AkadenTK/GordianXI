// src/Gordian.Core/Resources/Tables/ClientText.cs
using System;
using System.Text;

namespace Gordian.Core.Resources.Tables
{
    /// <summary>
    /// Text as the client's tables write it: Code Page 932, plus the client's own characters where CP932 has none.
    /// <list type="bullet">
    /// <item>0x85 0x40-0x80: Windows-1252's 0x80-0xBF in order (<see cref="Punctuation"/>, #1570). 0x8552 is the curly
    /// apostrophe of the Domain Invasion bead key items ("Fu’s bead"), 0x8557 a long dash. The order is the font sheet's own
    /// (<c>moji</c> cells 704-767).</item>
    /// <item>0x88 0x40-0x80: the accented letters À-ÿ in Latin-1 order (#1532): 0x8869 is é ("So, you're the new attaché.",
    /// Ru'Lude Gardens 10127, as the retail client on local LSB prints it, 2026-12-22), and the English tables also write à, ä,
    /// ç, è and ñ so.</item>
    /// <item>0x87 0xB2 / 0x87 0xB3: the curly quotes “ and ” (#1584), around the objective's name in basic message 704, "You
    /// have undertaken “Vanquish Multiple Enemies I.”" (retail client on local LSB, 2026-12-22).</item>
    /// </list>
    /// No character ends in 0x7F, as in Shift-JIS, so the last of each run is at 0x80.
    /// </summary>
    public static class ClientText
    {
        /// <summary>
        /// The characters of 0x8540-0x8580, one for each Windows-1252 code from 0x80 to 0xBF; '\0' for the five that code page
        /// leaves unassigned, whose cells in the font sheet are an empty box.
        /// </summary>
        public const string Punctuation =
            "€\0‚ƒ„…†‡ˆ‰Š‹Œ\0Ž\0" +
            "\0‘’“”•–—˜™š›œ\0žŸ" +
            "\u00A0¡¢£¤¥¦§¨©ª«¬\u00AD®¯" +
            "°±²³´µ¶·¸¹º»¼½¾¿";

        /// <summary>Code Page 932, or Latin-1 where the platform has no code page support.</summary>
        internal static readonly Encoding Cp932 = CreateCp932();

        private static Encoding CreateCp932()
        {
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                return Encoding.GetEncoding(932);
            }
            catch
            {
                return Encoding.Latin1;
            }
        }

        internal static bool IsLeadByte(byte b) => (b >= 0x81 && b <= 0x9F) || (b >= 0xE0 && b <= 0xFC);

        /// <summary>Decodes text without control codes (the caller has taken those out).</summary>
        public static string Decode(ReadOnlySpan<byte> text)
        {
            var result = new StringBuilder(text.Length);
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                byte b = text[i];
                if (!IsLeadByte(b) || i + 1 >= text.Length) continue;
                if (OwnCharacter(b, text[i + 1]) is char c)
                {
                    result.Append(Cp932.GetString(text.Slice(start, i - start))).Append(c);
                    start = i + 2;
                }
                i++;
            }
            return result.Append(Cp932.GetString(text.Slice(start))).ToString();
        }

        /// <summary>The client's own character for a two-byte code, or null for one CP932 decodes.</summary>
        private static char? OwnCharacter(byte lead, byte trail)
        {
            if (lead == 0x87 && trail is (0xB2 or 0xB3)) return trail == 0xB2 ? '“' : '”';
            if (lead is not (0x85 or 0x88) || trail is < 0x40 or 0x7F or > 0x80) return null;
            int index = trail == 0x80 ? 0x3F : trail - 0x40;
            if (lead == 0x88) return (char)('À' + index);
            return Punctuation[index] is var c and not '\0' ? c : null;
        }
    }
}
