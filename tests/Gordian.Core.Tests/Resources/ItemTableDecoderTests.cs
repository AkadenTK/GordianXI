// tests/Gordian.Core.Tests/Resources/ItemTableDecoderTests.cs
using System;
using System.Buffers.Binary;
using System.Text;
using Gordian.Core.Resources.Tables;
using Xunit;

namespace Gordian.Core.Tests.Resources
{
    public class ItemTableDecoderTests
    {
        [Fact]
        public void ItemTable_BitRotation_RoundTripsCorrectly()
        {
            byte[] original = new byte[] { 0x12, 0x34, 0xAB, 0xCD, 0x00, 0xFF, 0x55, 0xAA };
            byte[] decrypted = new byte[original.Length];

            ItemTableDecoder.DecryptBlock(original, decrypted);

            // Re-encrypt (rotate right by 3 / left by 5)
            byte[] reEncrypted = new byte[original.Length];
            for (int i = 0; i < decrypted.Length; i++)
            {
                byte b = decrypted[i];
                reEncrypted[i] = (byte)((b >> 3) | (b << 5));
            }

            Assert.Equal(original, reEncrypted);
        }

        [Fact]
        public void ItemTable_DetectStride_DistinguishesLegacyAndRetail()
        {
            byte[] legacyBuf = new byte[ItemTableDecoder.LegacyStride];
            legacyBuf[^1] = ItemTableDecoder.RecordTerminator;
            Assert.Equal(ItemTableDecoder.LegacyStride, ItemTableDecoder.DetectStride(legacyBuf));

            byte[] retailBuf = new byte[ItemTableDecoder.RetailStride];
            retailBuf[^1] = ItemTableDecoder.RecordTerminator;
            Assert.Equal(ItemTableDecoder.RetailStride, ItemTableDecoder.DetectStride(retailBuf));
        }

        [Fact]
        public void ItemTable_DecodeSingleRecord_ExtractsWeaponStatsAndDescription()
        {
            byte[] block = new byte[ItemTableDecoder.LegacyStride];
            block[^1] = ItemTableDecoder.RecordTerminator;

            // Header fields (Legacy)
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0, 4), 16420); // Kraken Club
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(0x04, 2), 0x0400); // Can equip
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(0x06, 2), 1);      // Stack 1
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(0x08, 2), 4);      // Weapon

            // Equipment fields
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(0x0E, 2), 63);     // Level 63
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(0x10, 2), 0x0001); // Main slot
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0x14, 4), 0x007FFFFE); // All jobs

            // Weapon fields
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(0x1C, 2), 11);     // DMG: 11
            BinaryPrimitives.WriteInt16LittleEndian(block.AsSpan(0x1E, 2), 264);      // Delay: 264
            block[0x22] = 11; // Club skill

            // Strings table at offset 0x38:
            // 4 strings (Name, LogName, LogPlural, Description)
            int strTablePos = 0x38;
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(strTablePos, 4), 4);

            int namePos = 0x80;
            int descPos = 0xA0;

            // String 0 (Name): offset
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(strTablePos + 4, 4), (uint)namePos);
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(strTablePos + 8, 4), 0);

            // String 3 (Desc): offset
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(strTablePos + 4 + (3 * 8), 4), (uint)descPos);
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(strTablePos + 8 + (3 * 8), 4), 0);

            // Write Name text:
            Encoding.ASCII.GetBytes("Kraken Club").CopyTo(block.AsSpan(namePos));
            block[namePos + 11] = 0;

            // Write Description text with stats:
            Encoding.ASCII.GetBytes("DMG:11 Delay:264 Additional effect: Attacks 2-8 times").CopyTo(block.AsSpan(descPos));
            block[descPos + 51] = 0;

            var item = ItemTableDecoder.DecodeSingleRecord(block, isRetail: false);

            Assert.NotNull(item);
            Assert.Equal(16420u, item.ItemId);
            Assert.Equal("Kraken Club", item.Name);
            Assert.Equal(63, item.Level);
            Assert.Equal(11, item.Damage);
            Assert.Equal(264, item.Delay);
            Assert.Equal(11, item.Skill);

            // Verify extracted stats
            Assert.True(item.ExtractedStats.TryGetValue("DMG", out int dmg));
            Assert.Equal(11, dmg);
            Assert.True(item.ExtractedStats.TryGetValue("Delay", out int delay));
            Assert.Equal(264, delay);
        }

        [Fact]
        public void RetailEquipment_ReadsItsUseCharges()
        {
            // Read against LandSandBoat item_usable.sql (2026-11-22): charges, activation (quarter seconds), use delay, reuse delay.
            string game = RetailData.SkipIfMissing();
            var rm = new Gordian.Core.Resources.ResourceManager(game);
            rm.InitializeFileTable();
            (byte, ushort, ushort, uint) Use(uint id)
            {
                Assert.True(rm.TryGetItem(id, out var r));
                return (r!.MaxCharges, r.CastTime, r.UseDelay, r.ReuseDelay);
            }
            Assert.Equal(((byte)1, (ushort)8, (ushort)10, 3600u), Use(26348)); // Living Bullet Pouch (armour)
            Assert.Equal(((byte)1, (ushort)32, (ushort)8, 600u), Use(28540)); // Warp Ring
            Assert.Equal(((byte)30, (ushort)32, (ushort)3, 60u), Use(17040)); // Warp Cudgel (weapon)
            Assert.Equal(((byte)0, (ushort)0, (ushort)0, 0u), Use(17440)); // Kraken Club: no Use
        }

        /// <summary>
        /// #799: an armour record's Use sits where a weapon keeps its damage, delay and skill, so only a weapon (type 4) reads
        /// the weapon fields. The Moogle Suit's 86400 s reuse delay (0x015180) read as skill 1, Hand-to-Hand. Legacy records
        /// put the type, slots and Use 2, 2 and 4 bytes earlier.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Armour_ReadsNoWeaponFieldsFromItsUse(bool isRetail)
        {
            byte[] block = new byte[isRetail ? ItemTableDecoder.RetailStride : ItemTableDecoder.LegacyStride];
            block[^1] = ItemTableDecoder.RecordTerminator;
            int type = isRetail ? 0x0A : 0x08, slots = isRetail ? 0x12 : 0x10, use = isRetail ? 0x20 : 0x1C;
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(0, 4), 10250);
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(type, 2), ItemTableDecoder.ArmorType);
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(slots, 2), 0x0020);  // body
            block[use] = 1;                                                             // charges
            block[use + 1] = 1;                                                         // activation
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(use + 2, 2), 30);    // use delay
            BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(use + 4, 4), 86400); // reuse delay

            var item = ItemTableDecoder.DecodeSingleRecord(block, isRetail);

            Assert.NotNull(item);
            Assert.Equal(86400u, item.ReuseDelay);
            Assert.Equal((0, (short)0, 0, (byte)0, (byte)0), ((int)item.Damage, item.Delay, (int)item.Dps, item.Skill, item.JugSize));
        }

        /// <summary>
        /// #799, retail DATs: armour whose reuse delay put a "skill" in the weapon fields (the 111 type-5 records with one,
        /// each equal to the reuse delay's third byte) decodes no weapon fields and keeps its Use.
        /// </summary>
        [Theory]
        [InlineData(10250u, 86400u)]  // Moogle Suit
        [InlineData(14532u, 604800u)] // Otoko Yukata
        [InlineData(24271u, 216000u)] // Prishe's Boots +1
        public void RetailArmour_DecodesNoWeaponFields(uint itemId, uint reuseDelay)
        {
            var item = RetailItem(itemId);
            Assert.Equal(reuseDelay, item.ReuseDelay);
            Assert.Equal((0, (short)0, 0, (byte)0), ((int)item.Damage, item.Delay, (int)item.Dps, item.Skill));
        }

        /// <summary>#799, retail DATs: weapons keep their skill, one with a Use too.</summary>
        [Theory]
        [InlineData(16465u, 2)]  // Bronze Knife: Dagger
        [InlineData(17040u, 11)] // Warp Cudgel: Club, with a Use
        public void RetailWeapons_KeepTheirSkill(uint itemId, byte skill)
        {
            Assert.Equal(skill, RetailItem(itemId).Skill);
        }

        /// <summary>An item decoded from the retail DATs (skips the test without the game install).</summary>
        private static Gordian.Core.Resources.Models.ItemRecord RetailItem(uint itemId)
        {
            string game = RetailData.SkipIfMissing();
            var rm = new Gordian.Core.Resources.ResourceManager(game);
            rm.InitializeFileTable();
            Assert.True(rm.TryGetItem(itemId, out var item));
            return item!;
        }
    }
}
