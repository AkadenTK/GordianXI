// tests/Gordian.Core.Tests/Resources/ClientTextTests.cs
using Gordian.Core.Resources.Tables;
using Xunit;

namespace Gordian.Core.Tests.Resources
{
    /// <summary>The client's own two-byte characters among CP932's (#1532, #1570, #1584).</summary>
    public class ClientTextTests
    {
        [Theory]
        [InlineData(new byte[] { 0x85, 0x40 }, "€")]         // the run's ends, and both sides of the 7F no character ends in
        [InlineData(new byte[] { 0x85, 0x7E }, "¾")]
        [InlineData(new byte[] { 0x85, 0x80 }, "¿")]
        [InlineData(new byte[] { 0x85, 0x52 }, "’")]
        [InlineData(new byte[] { 0x85, 0x57 }, "—")]
        [InlineData(new byte[] { 0x85, 0x69 }, "©")]
        [InlineData(new byte[] { 0x87, 0xB2, 0x41, 0x87, 0xB3 }, "“A”")]
        [InlineData(new byte[] { 0x88, 0x69 }, "é")]
        [InlineData(new byte[] { 0x87, 0x93 }, "∮")]         // CP932's own
        [InlineData(new byte[] { 0x81, 0x85, 0x52 }, "≦R")]  // 85 is a trail byte here
        public void Decode_ReadsTheClientsCharacters(byte[] text, string expected) => Assert.Equal(expected, ClientText.Decode(text));

        [Fact]
        public void Decode_LeavesUnassignedAndCutOffCodesToTheCodePage()
        {
            Assert.DoesNotContain('\0', ClientText.Decode(new byte[] { 0x85, 0x41 }));  // Windows-1252 has no 0x81
            Assert.StartsWith("a", ClientText.Decode(new byte[] { 0x61, 0x85 }));
            Assert.Equal(string.Empty, ClientText.Decode(default));
            Assert.Equal(64, ClientText.Punctuation.Length);
        }
    }
}
