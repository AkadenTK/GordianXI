// tests/Gordian.App.Tests/Graphics/StockUiChatWindowWaitArrowTests.cs
using System;
using System.Collections.Generic;
using Gordian.App.Graphics;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>The page-wait arrow's row in a log window (#1192).</summary>
    public class StockUiChatWindowWaitArrowTests
    {
        private static (ChatLogRow Row, ChatLogLine Line) Row(ChatLogChannel channel, string text) =>
            (new ChatLogRow(0, text.Length), new ChatLogLine(channel, text, DateTime.UnixEpoch));

        [Fact]
        public void TheArrowStaysOnTheWaitingLine_WhenALinePrintsBelowIt()
        {
            // Retail kept the arrow after Endracion's line with "Bevel falls to the ground." under it (local LSB, 2026-12-13).
            var rows = new List<(ChatLogRow, ChatLogLine)>
            {
                Row(ChatLogChannel.Combat, "Astrolabe falls to the ground."),
                Row(ChatLogChannel.Dialog, "Endracion : Only citizens of San d'Oria may apply for missions here."),
                Row(ChatLogChannel.Dialog, "Endracion : An earlier line."),
            };
            Assert.Equal(1, StockUiChatWindow.WaitingLineRow(rows));
        }

        [Fact]
        public void TheNewestRowCarriesIt_WhenTheDialogLineIsNewest_AndNoRowWithoutADialogLine()
        {
            Assert.Equal(0, StockUiChatWindow.WaitingLineRow(new[] { Row(ChatLogChannel.Dialog, "Moogle : Welcome, Master!") }));
            Assert.Equal(-1, StockUiChatWindow.WaitingLineRow(new[] { Row(ChatLogChannel.Say, "Hello") }));
        }
    }
}
