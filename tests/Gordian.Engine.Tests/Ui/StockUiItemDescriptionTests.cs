// tests/Gordian.Engine.Tests/Ui/StockUiItemDescriptionTests.cs
using Gordian.Core.Resources.Models;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Ui
{
    /// <summary>The item info window's slot and races line (<see cref="StockUiItemDescription.SlotLine"/>).</summary>
    public class StockUiItemDescriptionTests
    {
        /// <summary>
        /// #799: armour with a weapon skill in its item DAT record shows its slot, as retail does (retail client on local
        /// LSB, 2026-12-06); an item that equips in a weapon slot still names its skill.
        /// </summary>
        [Theory]
        [InlineData(1, 0x0020, "[Body]All Races")] // Moogle Suit (10250): Hand-to-Hand, body
        [InlineData(9, 0x0020, "[Body]All Races")] // Otoko Yukata (14532): Katana, body
        [InlineData(3, 0x0100, "[Feet]All Races")] // Prishe's Boots +1 (24271): Sword, feet
        [InlineData(1, 0x0001, "(Hand-to-Hand)All Races")] // cesti: main
        [InlineData(2, 0x0003, "(Dagger)All Races")] // dagger: main and sub
        [InlineData(25, 0x0004, "(Archery)All Races")] // bow: range
        [InlineData(27, 0x0008, "(Throwing)All Races")] // shuriken: ammo
        [InlineData(0, 0x0010, "[Head]All Races")] // plain armour
        public void SlotLine_NamesTheSkillOnlyForAWeaponSlot(byte skill, ushort slots, string expected)
        {
            var record = new ItemRecord { Skill = skill, EquipSlotsMask = slots, RacesMask = 0x1FE };
            Assert.Equal(expected, StockUiItemDescription.SlotLine(record));
        }
    }
}
