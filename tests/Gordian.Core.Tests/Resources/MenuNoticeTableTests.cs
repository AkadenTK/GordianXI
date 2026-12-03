// tests/Gordian.Core.Tests/Resources/MenuNoticeTableTests.cs
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using Gordian.Core.Resources.Tables;
using Xunit;

namespace Gordian.Core.Tests.Resources
{
    /// <summary>The menus' notices (ROM/165/73, <c>XISTRING</c>; #756): where the table is read from, and what a missing or bad file gives.</summary>
    public class MenuNoticeTableTests
    {
        /// <summary>An <c>XISTRING</c> file of <paramref name="count"/> rows, row n "Row n." except the rows given.</summary>
        private static byte[] XiString(int count, int row, string text)
        {
            var data = new System.Collections.Generic.List<byte>();
            var offsets = new int[count];
            for (int i = 0; i < count; i++)
            {
                offsets[i] = data.Count;
                data.AddRange(Encoding.ASCII.GetBytes(i == row ? text : $"Row {i}."));
                data.Add(0);
            }
            int dataStart = 0x38 + count * 12;
            var file = new byte[dataStart + data.Count];
            "XISTRING"u8.CopyTo(file);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x24), count);
            for (int i = 0; i < count; i++) BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(0x38 + i * 12), offsets[i]);
            data.CopyTo(file, dataStart);
            return file;
        }

        [Fact]
        public void Load_ReadsRom165_73_AndTheOfferRow()
        {
            string? asked = null;
            var table = MenuNoticeTable.Load(path =>
            {
                asked = path;
                return XiString(30, MenuNoticeTable.OfferToTrade, "You offer to trade with %s.");
            });
            Assert.Equal(Path.Combine("ROM", "165", "73.DAT"), asked);
            Assert.NotNull(table);
            Assert.Equal("You offer to trade with %s.", table![MenuNoticeTable.OfferToTrade]);
        }

        [Fact]
        public void Load_MissingUnreadableOrNotXiString_IsNull()
        {
            Assert.Null(MenuNoticeTable.Load(_ => null));
            Assert.Null(MenuNoticeTable.Load(_ => "d_msg\0\0\0"u8.ToArray()));
            Assert.Null(MenuNoticeTable.Load(_ => throw new IOException("locked")));
        }
    }
}
