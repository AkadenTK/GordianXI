// src/Gordian.Engine/Ui/StockUiAugmentTable.cs
using System;

namespace Gordian.Engine.Ui
{
    /// <summary>
    /// Whom an augment effect is for: the wearer, or a pet, which the item description lists after its own heading line
    /// (the strings of <c>ROM/220/58</c>: 128 "Pet:", 135 "Avatar:", 2042 "Alter Ego:", 2043 "Luopan:", 2044 "Wyvern:",
    /// 2045 "Automaton:").
    /// </summary>
    public enum StockUiAugmentTarget : byte
    {
        Self,
        Pet,
        Avatar,
        Wyvern,
        Automaton,
        Luopan,
        AlterEgo,
    }

    /// <summary>
    /// One effect of an augment: a string of the augment string table (<c>ROM/220/58</c>, a printf format such as
    /// "Accuracy%+d" or "\"Blood Pact\" ability delay -%d") and how its value follows the augment's 5-bit value
    /// <c>v</c>: <see cref="Base"/> + <c>v</c> x <see cref="Step"/> / <see cref="Divisor"/> (integer division). A string
    /// that writes its own minus ("-%d") takes the value as a positive number. <see cref="Prefix"/>, when not 0, is a
    /// heading string of the same table printed before <see cref="Text"/> on the same line: a weapon skill's name
    /// (640-757, "Backhand Blow:") before 47 "DMG:%+d%%", or 2009 "All Attr." before 2000 "%+d" for a mezzotint.
    /// </summary>
    public readonly record struct StockUiAugmentEffect(ushort Text, short Base, short Step = 1, byte Divisor = 1, StockUiAugmentTarget Target = StockUiAugmentTarget.Self, ushort Prefix = 0)
    {
        /// <summary>The effect's value for the augment's 5-bit value <paramref name="v"/>.</summary>
        public int ValueAt(int v) => Base + v * Step / Math.Max((int)Divisor, 1);
    }

    /// <summary>
    /// The standard augments (augment kind 2: the five 16-bit slots after the kind bytes, an 11-bit augment id and a
    /// 5-bit value; four slots and a trial number on a Magian trial item) by augment id: the effects each prints.
    /// </summary>
    public static partial class StockUiAugmentTable
    {
        /// <summary>The effects of standard augment <paramref name="id"/>, empty for an id the table does not know.</summary>
        public static ReadOnlySpan<StockUiAugmentEffect> EffectsOf(ushort id) =>
            Standard.TryGetValue(id, out var effects) ? effects : ReadOnlySpan<StockUiAugmentEffect>.Empty;
    }
}
