// tests/Gordian.Core.Tests/Resources/KeyItemRealDataTests.cs
using System.IO;
using Gordian.Core.Resources;
using Xunit;

namespace Gordian.Core.Tests.Resources
{
    /// <summary>
    /// Resolves key-item names against the retail EN key-item table (ROM/175/35), when an install is present (#89).
    /// Ids are from LandSandBoat's key item list; the table stores them sparse and in category order.
    /// </summary>
    public class KeyItemRealDataTests
    {
        private static string GameDirectory => RetailData.GameDirectory ?? string.Empty;

        [Theory]
        [InlineData(1u, "Zeruhn report")]
        [InlineData(8u, "airship pass")]
        [InlineData(512u, "Moghancement: Fire")]
        [InlineData(1271u, "traverser stone")]
        [InlineData(3072u, "Chocobo companion")]
        [InlineData(3142u, "Fu’s bead")]                    // 85 52 (#1570)
        [InlineData(924u, "Bronze Ribbon of Service ∮")]
        public void KeyItemName_ResolvesById(uint keyItemId, string expected)
        {
            RetailData.SkipIfMissing();
            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();

            Assert.True(rm.TryGetKeyItemName(keyItemId, out var name));
            // Mount key items carry a leading note glyph in the table ("♪Chocobo companion").
            Assert.EndsWith(expected, name);
        }

        /// <summary>The articles the retail client prints (local LSB, 2026-12-22, #1531): the table's own, "a Ivory Key" included.</summary>
        [Theory]
        [InlineData(1u, "the")]     // Zeruhn report
        [InlineData(3u, "a")]       // blue acidity tester
        [InlineData(56u, "an")]     // archducal audience permit
        [InlineData(1109u, "a")]    // Ivory Key
        [InlineData(19u, "some")]   // clock tower oil
        public void KeyItemArticle_ComesFromTheTable(uint keyItemId, string expected)
        {
            RetailData.SkipIfMissing();
            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();

            Assert.True(rm.TryGetKeyItemArticle(keyItemId, out var article));
            Assert.Equal(expected, article);
            Assert.False(rm.TryGetKeyItemArticle(0xFFFFF, out _));
        }
    }
}
