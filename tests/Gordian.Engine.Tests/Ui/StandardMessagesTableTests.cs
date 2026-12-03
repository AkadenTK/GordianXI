// tests/Gordian.Engine.Tests/Ui/StandardMessagesTableTests.cs
using System;
using System.IO;
using Gordian.Core.Network.Packets;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Ui
{
    /// <summary>
    /// Tests that replace <see cref="StandardMessages.TableText"/>, a static every <c>CharacterSession</c> also sets when it
    /// is built: they run on their own, after the parallel tests, so a session built by another test cannot swap the table
    /// mid-test (the style lock test failed now and then in a full run, #756).
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class StandardMessagesTableCollection
    {
        public const string Name = "StandardMessagesTable";
    }

    [Collection(StandardMessagesTableCollection.Name)]
    public sealed class StandardMessagesTableTests
    {
        private static string GameDirectory => RetailData.GameDirectory ?? string.Empty;

        [Fact]
        public void StyleLockMessages_PrintFromTheSystemMessageTable()
        {
            var previous = StandardMessages.TableText;
            try
            {
                StandardMessages.TableText = (id, _) => id == 267 ? "Style lock mode enabled." : null;
                Assert.Equal("Style lock mode enabled.", StandardMessages.FormatMessage(new SystemMessage(0, 0, 267, 0, string.Empty, DateTime.UtcNow)));
                Assert.Equal("Msg#268", StandardMessages.FormatMessage(new SystemMessage(0, 0, 268, 0, string.Empty, DateTime.UtcNow)));
            }
            finally
            {
                StandardMessages.TableText = previous;
            }

            // The retail table (ROM/27/76, file 7031) holds MsgStd 267-270 (round 1 printed them as "Msg#267" / "Msg#268").
            string path = Path.Combine(GameDirectory, "ROM", "27", "76.DAT");
            if (!File.Exists(path)) return;
            var tables = new Gordian.Core.Resources.Tables.ClientMessageTables(id => id == Gordian.Core.Resources.Tables.ClientMessageTables.SystemMessagesFileId ? File.ReadAllBytes(path) : null);
            Assert.Equal("Style lock mode enabled.", tables.SystemMessages!.GetPlainText(267).Trim());
            Assert.Equal("Style lock mode disabled.", tables.SystemMessages!.GetPlainText(268).Trim());
        }
    }
}
