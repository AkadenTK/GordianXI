// tests/Gordian.Core.Tests/Shared/ItemExtDataBuilder.cs
namespace Gordian.Tests.Shared
{
    /// <summary>Item extra data (24 bytes) as the server sends it, for tests. Compiled into both test projects.</summary>
    internal static class ItemExtDataBuilder
    {
        /// <summary>
        /// An augmented piece with one standard augment, as LandSandBoat writes it for <c>!additem 16465 1 1 3</c>: augment
        /// kind 2, sub-kind 3, then augment id 1 with value 3 (<c>02 03 01 18</c>), the rest zero (#657).
        /// </summary>
        public static byte[] OneAugment()
        {
            var ext = new byte[24];
            ext[0] = 2;
            ext[1] = 3;
            ext[2] = 0x01;
            ext[3] = 0x18;
            return ext;
        }
    }
}
