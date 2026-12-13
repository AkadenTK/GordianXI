// tests/Gordian.Core.Tests/Resources/StatusInfoTableTests.cs
using System.IO;
using System.Numerics;
using System.Text;
using Gordian.Core.Resources.Tables;
using Gordian.Tests.Shared;
using Xunit;

namespace Gordian.Core.Tests.Resources
{
    /// <summary>The status resource DAT's help lines and cancel flags (ROM/119/57, #952).</summary>
    public class StatusInfoTableTests
    {
        /// <summary>
        /// Builds a record header as the file stores it: id, flags and help line, every byte rotated one place (right for
        /// <paramref name="key"/> 0, left otherwise), then byte 12 set so the key the table reads (the bit counts of bytes 2
        /// and 12 less that of 11, modulo 5) is <paramref name="key"/>.
        /// </summary>
        private static void WriteRecord(byte[] file, int index, string text, bool canCancel, int key)
        {
            var header = new byte[StatusInfoTable.HeaderSize];
            header[0] = (byte)index;
            header[1] = (byte)(index >> 8);
            if (canCancel) header[2] = 0x80;
            Encoding.ASCII.GetBytes(text).CopyTo(header, 0x2C);
            bool rotateRight = key == 0;
            for (int i = 0; i < header.Length; i++)
            {
                byte b = header[i];
                header[i] = rotateRight ? (byte)(b >> 1 | b << 7) : (byte)(b << 1 | b >> 7);
            }
            // Byte 11 cleared and byte 12 given the bits the key still needs (their decoded values are not read).
            header[11] = 0;
            int bits = ((key - BitOperations.PopCount(header[2])) % 5 + 5) % 5;
            header[12] = (byte)((1 << bits) - 1);
            header.CopyTo(file, index * StatusInfoTable.RecordSize);
        }

        [Fact]
        public void Parse_UndoesEitherRotation_AndReadsTheHelpLineAndCancelFlag()
        {
            var file = new byte[3 * StatusInfoTable.RecordSize];
            WriteRecord(file, 0, "You are rooted to the spot.", canCancel: false, key: 0);
            WriteRecord(file, 1, "Defense is enhanced.", canCancel: true, key: 1);
            WriteRecord(file, 2, "Never read.", canCancel: true, key: 3);

            var table = StatusInfoTable.Parse(file);

            Assert.NotNull(table);
            Assert.Equal(3, table!.Count);
            Assert.Equal(new StatusInfo("You are rooted to the spot.", false), table[0]);
            Assert.Equal(new StatusInfo("Defense is enhanced.", true), table[1]);
            Assert.Null(table[2]);                     // a key other than 0 or 1: unknown, left out
            Assert.Null(table[3]);
            Assert.Null(table[-1]);
        }

        [Fact]
        public void Load_ReadsRom119_57_AndIsNullWithoutIt()
        {
            string? asked = null;
            var table = StatusInfoTable.Load(path => { asked = path; return new byte[StatusInfoTable.RecordSize]; });
            Assert.Equal(Path.Combine("ROM", "119", "57.DAT"), asked);
            Assert.NotNull(table);
            Assert.Null(StatusInfoTable.Load(_ => null));
            Assert.Null(StatusInfoTable.Parse(new byte[16]));
        }

        /// <summary>
        /// Retail's help bar for the 15 effects the maintainer captured (#952, retail on local LandSandBoat, 2026-12-08), and the
        /// cancel flag: Shell went at Confirm, Slow did not; songs, Food and Signet can't be cancelled in retail either.
        /// </summary>
        [Theory]
        [InlineData(33, "Attack speed is increased.", true)]
        [InlineData(40, "Defense is enhanced.", true)]
        [InlineData(41, "Magic defense is enhanced.", true)]
        [InlineData(42, "HP are gradually restored.", true)]
        [InlineData(43, "MP are gradually restored.", true)]
        [InlineData(36, "Shadow images absorb a single attack directed at you.", true)]
        [InlineData(37, "Reduces damage you receive.", true)]
        [InlineData(39, "Reduces chance of having a spell interrupted.", true)]
        [InlineData(116, "Gives you a certain amount of damage resistance.", true)]
        [InlineData(69, "Enemies are less likely to detect you by sight.", true)]
        [InlineData(71, "Enemies are less likely to detect you by sound.", true)]
        [InlineData(4, "Paralysis is affecting your ability to act.", false)]
        [InlineData(12, "Increased gravity is slowing down your movement.", false)]
        [InlineData(13, "Your attack speed is reduced.", false)]
        [InlineData(135, "You are gradually losing HP and your attacks are weakened.", false)]
        [InlineData(233, "An ability is restoring your HP.", false)]
        public void RetailData_MatchesRetailsHelpBar(int statusId, string effect, bool canCancel)
        {
            string dir = RetailData.SkipIfMissing();
            var table = StatusInfoTable.Load(path => File.ReadAllBytes(Path.Combine(dir, path)));
            Assert.Equal(new StatusInfo(effect, canCancel), table![statusId]);
        }

        [Fact]
        public void RetailData_EveryRecordDecodes_AndSongsFoodAndSignetCannotBeCancelled()
        {
            string dir = RetailData.SkipIfMissing();
            var table = StatusInfoTable.Load(path => File.ReadAllBytes(Path.Combine(dir, path)))!;
            Assert.Equal(640, table.Count);
            for (int id = 0; id < table.Count; id++)
            {
                Assert.True(table[id] is { Description.Length: > 0 }, $"status {id}");
            }
            foreach (int id in new[] { 195, 214, 251, 253, 310 }) Assert.False(table[id]!.Value.CanCancel, $"status {id}");
        }
    }
}
