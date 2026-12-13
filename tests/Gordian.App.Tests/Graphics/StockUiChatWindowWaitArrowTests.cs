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
            Assert.Equal(1, StockUiChatWindow.WaitingLineRow(rows, 2));
        }

        [Fact]
        public void TheNewestRowCarriesIt_WhenTheDialogLineIsNewest_AndNoRowWithoutADialogLine()
        {
            Assert.Equal(0, StockUiChatWindow.WaitingLineRow(new[] { Row(ChatLogChannel.Dialog, "Moogle : Welcome, Master!") }, 1));
            Assert.Equal(-1, StockUiChatWindow.WaitingLineRow(new[] { Row(ChatLogChannel.Say, "Hello") }, 1));
        }

        [Fact]
        public void NoArrow_OnADialogLineOlderThanTheWaitingOne()
        {
            // The event message mode shows the waiting line on the screen: an earlier NPC line in the log gets no arrow.
            var rows = new[] { Row(ChatLogChannel.Combat, "Astrolabe falls to the ground."), Row(ChatLogChannel.Dialog, "Moogle : Earlier.") };
            Assert.Equal(-1, StockUiChatWindow.WaitingLineRow(rows, 0));
            Assert.Equal(-1, StockUiChatWindow.WaitingLineRow(rows, 1));
        }

        [Fact]
        public void AWrappedWaitingLine_CarriesTheArrowOnItsLastRow()
        {
            var line = new ChatLogLine(ChatLogChannel.Dialog, "Endracion : a long line", DateTime.UnixEpoch);
            var rows = new[] { (new ChatLogRow(12, 11), line), (new ChatLogRow(0, 12), line) };
            Assert.Equal(0, StockUiChatWindow.WaitingLineRow(rows, 1));
        }
    }
}
