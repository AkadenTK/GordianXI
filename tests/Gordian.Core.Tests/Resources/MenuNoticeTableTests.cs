// tests/Gordian.Core.Tests/Resources/MenuNoticeTableTests.cs
using System;
using System.IO;
using Gordian.Core.Resources.Tables;
using Xunit;

namespace Gordian.Core.Tests.Resources
{
    /// <summary>The menus' notices (ROM/165/73, <c>XISTRING</c>; #756): where the table is read from, and what a missing or bad file gives.</summary>
    public class MenuNoticeTableTests
    {
        [Fact]
        public void Load_ReadsRom165_73_AndTheOfferRow()
        {
            string? asked = null;
            var table = MenuNoticeTable.Load(path =>
            {
                asked = path;
                var rows = new string[30];
                for (int i = 0; i < rows.Length; i++) rows[i] = $"Row {i}.";
                rows[MenuNoticeTable.OfferToTrade] = "You offer to trade with %s.";
                return XiStringFileBuilder.Build(rows);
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
