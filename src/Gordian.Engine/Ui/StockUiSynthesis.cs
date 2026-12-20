// src/Gordian.Engine/Ui/StockUiSynthesis.cs
using System;
using System.Collections.Generic;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources.Models;
using Gordian.Core.World;

namespace Gordian.Engine.Ui
{
    /// <summary>
    /// One filled slot of the synthesis grid: the item, how many of it, and the inventory slot of the stack they all come from
    /// (0 for an item a History recipe needs and the inventory lacks).
    /// </summary>
    public readonly record struct StockUiSynthesisSlot(ushort ItemId, uint Count, byte InventorySlot)
    {
        /// <summary>Whether the inventory lacks this item of a History recipe: the grid marks it with a red X (#1412).</summary>
        public bool IsMissing => InventorySlot == 0;
    }

    /// <summary>The crystal of an open synthesis grid: its item id and inventory slot (0 when none of it is held).</summary>
    public readonly record struct StockUiSynthesisCrystal(ushort ItemId, byte InventorySlot);

    /// <summary>
    /// The stock Synthesis windows (#330) from the English menu DAT (39542, ROM/119/51; read 2026-10-18 with the menu dump,
    /// help text from ROM/165/75, titles from ROM/165/76), laid out after the maintainer's retail captures
    /// (<c>Synthesis.png</c>, <c>Crystal_Synthesis.png</c>, <c>Synthesis_History.png</c>, 2026-10-16) and the video
    /// <c>Synth_Wind_Fire_Lightning_Breaks.mp4</c> (2026-10-16/17, the Items window's Use on a crystal, 33-42 s):
    /// <list type="bullet">
    /// <item><c>cmbmenu</c> (top right 384,48, 112 x 42, title 170 "Synthesis"): Crystal Synthesis (windowps #685, help 819
    /// "Expend crystals and synthesize items.") and History (#686, help 820 "View the list of previously synthesized items.").
    /// The main menu's Synthesis (help 816) opens it.</item>
    /// <item>Crystal Synthesis lists the inventory's crystals in <c>inventor</c> ("Items 3/30", "Select an item.").</item>
    /// <item><c>tskill1</c> (16,48, 182 x 94, title 114 "Synthesis", help 492 "Select the items you wish to synthesize.",
    /// cursor <c>anc_equi</c>): the 4 x 2 grid (buttons 1-8, 32 x 32 at (7,22) + 34 n) with OK (9, help 493 "Synthesize this
    /// combination of items.") and Cancel (10, help 379). The client draws the crystal's icon and its element word
    /// (<see cref="ElementWord"/>) in the frame's top band, each slot's item icon with the count over its bottom right, and the
    /// inventory list beside it at x 198 (<c>inventor</c>, help 7 "Select materials for synthesis." while it has the cursor).
    /// Confirm on a slot gives the list the cursor; a stack asks "No. of Items" (<c>itemctrl</c> under the grid, help 268); the
    /// item goes in and the cursor stays on its slot (retail on local LSB, 2026-12-12, #1156). Confirm on a filled slot opens
    /// the list and keeps the item; a stack holds one slot, so picking it again for its own slot empties that slot and
    /// picking it for another moves it, while another stack of the same item fills a slot of its own (retail on local LSB,
    /// 2026-12-14, #1255, and 2026-12-19, #1412). The crystal in use, worn items and stacks priced in the bazaar are greyed
    /// in the list, stacks placed in the grid salmon. OK sends C2S 0x096 and the windows close back to the
    /// menu they came from; Cancel goes back to the crystal list, and the cancel key only moves the cursor to Cancel (#1156).</item>
    /// <item>History: the grid with <c>cmbhlst</c> (the same list frame, title 170) beside it listing the recipes done
    /// (<see cref="SynthesisHistory"/>), the selected recipe shown in the grid and its result described under the grid;
    /// "+ : Synthesis Options" (<c>cmbhwin</c>, top right, title 171 "Favorites": Favorite, help 817, and Unfavorite, help
    /// 818) marks a recipe.</item>
    /// </list>
    /// Packet: C2S 0x096 COMBINE_ASK (<see cref="CraftingPacketBuilders.BuildCombineAsk"/>, XiPackets world/client/0x0096,
    /// LandSandBoat c2s/0x096_combine_ask): the crystal, then up to eight ingredient items, one entry per item.
    /// PROVISIONAL (not in the captures): the History list's order, where the cursor starts in a grid's first material list
    /// (here its first row; later ones open where the last was left, as retail's do, #1156).
    /// </summary>
    public static class StockUiSynthesis
    {
        public const string Menu = "cmbmenu";
        public const int CrystalSynthesisButton = 1, HistoryButton = 2;

        public const string GridMenu = "tskill1";
        public const int SlotCount = 8, OkButton = 9, CancelButton = 10;

        public const string HistoryListMenu = "cmbhlst";

        /// <summary>The History list's options ("+ : Synthesis Options", PC keyboard art; <c>cmbh</c> is the gamepad one).</summary>
        public const string OptionsMenu = "cmbhwin";
        public const int FavoriteButton = 1, UnfavoriteButton = 2;

        /// <summary>Layout x of the material and History lists, right beside the grid (16 + 182; video and capture).</summary>
        public const int ListX = 198;

        /// <summary>Layout x of the grid's item description, under the grid (16, layout y 240; video 2026-10-16).</summary>
        public const int DescriptionX = 16;

        /// <summary>The most ingredient items one synthesis takes (C2S 0x096's eight entries).</summary>
        public const int MaxIngredients = CraftingPacketBuilders.MaxIngredients;

        /// <summary>Help text ids (ROM/165/75): "Select materials for synthesis.", "Synthesize this combination of items.".</summary>
        public const int HelpSelectMaterials = 7, HelpSynthesize = 493;

        /// <summary>Titles (ROM/165/76 #114 / #170): the grid's and the History list's help bar.</summary>
        public const string Title = "Synthesis";

        /// <summary>
        /// How long the result's item info stays up after the character's own successful synthesis: 4.94 s on retail from the
        /// middle of its opening to the middle of its closing, each about 0.3 s (local LSB, 2026-12-14, 13 fps, #1255). It
        /// opens and closes with the window effect (<see cref="StockUiWindowEffect"/>; retail on local LSB, 2026-12-17,
        /// #1337), the closing starting once this time is up.
        /// </summary>
        public static readonly TimeSpan ResultInfoDuration = TimeSpan.FromSeconds(5);

        /// <summary>
        /// OK's refusals, the grid staying open: with nothing in the grid (ROM/165/70 #99, in the client error colour) and with
        /// more than <see cref="MaxIngredients"/> items in it (ROM/165/72 #15, in the Basic system messages colour; retail on
        /// local LSB, 2026-12-19, #1412).
        /// </summary>
        public const string NoMaterialsMessage = "You must specify the correct materials.", TooManyMaterialsMessage = "Too many materials.";

        /// <summary>The lock message retail prints when a synthesis is already running (pink; capture 2026-10-07).</summary>
        public const string LockedMessage = "You cannot use that command during synthesis.";

        /// <summary>
        /// The crystal's element (0 Fire, 1 Ice, 2 Wind, 3 Earth, 4 Lightning, 5 Water, 6 Light, 7 Dark), or -1 for an item
        /// that is not a crystal. Crystals 4096-4103, their HQ forms 4238-4245 and 6506-6513 run in that order (item ids from
        /// LandSandBoat's <c>items.h</c>, <c>synthutils::crystalProps</c>).
        /// </summary>
        public static int ElementOf(ushort itemId) => itemId switch
        {
            >= 4096 and <= 4103 => itemId - 4096,
            >= 4238 and <= 4245 => itemId - 4238,
            >= 6506 and <= 6513 => itemId - 6506,
            _ => -1,
        };

        /// <summary>The plain crystal (4096-4103) of an element.</summary>
        public static ushort BaseCrystal(int element) => (ushort)(4096 + element);

        /// <summary>
        /// The word the grid shows after the crystal's icon: Fire "Heat", Ice "Congeal", Wind "Carve", Earth "Bond", Lightning
        /// "Split", Water "Dissolve", Light "Restore", Dark "Decay" (Heat, Carve and Split from the video, 2026-10-16; all eight
        /// from the retail client on local LSB, 2026-12-12, #1156).
        /// </summary>
        public static string ElementWord(int element) => element switch
        {
            0 => "Heat",
            1 => "Congeal",
            2 => "Carve",
            3 => "Bond",
            4 => "Split",
            5 => "Dissolve",
            6 => "Restore",
            7 => "Decay",
            _ => string.Empty,
        };

        /// <summary>
        /// The inventory's crystals for the Crystal Synthesis list, in the client's order. A stack priced in the bazaar is
        /// greyed and Confirm on it does nothing (retail on local LSB, 2026-12-19, #1411).
        /// </summary>
        public static List<StockUiItemRow> CrystalRows(List<StockUiItemRow> inventoryRows, InventoryState? inventory)
        {
            var rows = new List<StockUiItemRow>();
            foreach (var row in inventoryRows)
            {
                if (ElementOf(row.ItemId) >= 0) rows.Add(IsInBazaar(inventory, row) ? row with { Greyed = true } : row);
            }
            return rows;
        }

        /// <summary>Whether a row's stack has a price in the character's own bazaar: synthesis does not take from it (#1411).</summary>
        private static bool IsInBazaar(InventoryState? inventory, StockUiItemRow row) =>
            inventory != null && inventory.TryGetItem(row.Container, row.Slot, out var item) && item.Price > 0;

        /// <summary>The slot (0-7) holding a row's stack, or -1: a stack holds one slot at most (#1412).</summary>
        public static int SlotOf(IReadOnlyList<StockUiSynthesisSlot?> slots, StockUiItemRow row)
        {
            if (row.Container != ContainerId.Inventory) return -1;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i] is { } s && s.ItemId == row.ItemId && s.InventorySlot == row.Slot) return i;
            }
            return -1;
        }

        /// <summary>How many items the grid holds in all.</summary>
        public static uint TotalPlaced(IReadOnlyList<StockUiSynthesisSlot?> slots)
        {
            uint n = 0;
            foreach (var slot in slots) n += slot?.Count ?? 0;
            return n;
        }

        /// <summary>
        /// The material list beside the grid: the inventory in the client's order, the crystal in use, worn items, linkshell
        /// items and stacks priced in the bazaar (#1411) greyed, stacks in the grid marked (salmon, #1255; only the stack
        /// picked, not the item's others: retail on local LSB, 2026-12-19, #1412). Retail greys only the stack the crystal
        /// comes from: with two Wind Crystal stacks (12 and 2) the other one stayed white, whichever was in use, opened from
        /// Crystal Synthesis or from Items' Use. It greys every linkshell item (DAT type 6: the pearlsack worn or not), while
        /// other Ex and Rare items (a Beastmen's Seal, a Warp Ring) stay white (local LSB, 2026-12-17, #1337).
        /// Confirm on a greyed row does nothing (<see cref="StockUiMenuController"/>'s material pick).
        /// </summary>
        public static List<StockUiItemRow> MaterialRows(List<StockUiItemRow> inventoryRows, InventoryState? inventory, StockUiSynthesisCrystal crystal,
            IReadOnlyList<StockUiSynthesisSlot?> slots, Func<ushort, ItemRecord?>? lookup)
        {
            var rows = new List<StockUiItemRow>(inventoryRows.Count);
            foreach (var row in inventoryRows)
            {
                bool isCrystal = row.Container == ContainerId.Inventory && row.Slot == crystal.InventorySlot && row.ItemId == crystal.ItemId;
                var r = row with { PlacedIn = SlotOf(slots, row) >= 0 ? StockUiRowPlacedIn.SynthesisGrid : StockUiRowPlacedIn.None };
                if (isCrystal || row.Equipped || IsInBazaar(inventory, row) || lookup?.Invoke(row.ItemId)?.ItemType == StockUiItems.ItemTypeLinkshell)
                    r = r with { Greyed = true };
                rows.Add(r);
            }
            return rows;
        }

        /// <summary>
        /// Expands the grid into C2S 0x096's ingredient list: one entry per item, each with the inventory slot of its stack, in
        /// grid order (retail sent slots 21, 21, 20 for two and one zinc ore; local LSB, 2026-12-19, #1412). Returns null with
        /// the item short when a stack no longer holds what was placed, or when the grid holds no item or more than eight.
        /// </summary>
        public static (ushort ItemId, byte Slot)[]? Expand(InventoryState? inventory, IReadOnlyList<StockUiSynthesisSlot?> slots, out ushort shortItem)
        {
            shortItem = 0;
            if (inventory == null || TotalPlaced(slots) is 0 or > MaxIngredients) return null;
            var result = new List<(ushort, byte)>(MaxIngredients);
            foreach (var entry in slots)
            {
                if (entry is not { } s) continue;
                if (s.IsMissing || !inventory.TryGetItem(ContainerId.Inventory, s.InventorySlot, out var held) || held.ItemId != s.ItemId || held.Count < s.Count)
                {
                    shortItem = s.ItemId;
                    return null;
                }
                for (uint i = 0; i < s.Count; i++) result.Add((s.ItemId, s.InventorySlot));
            }
            return result.ToArray();
        }

        /// <summary>
        /// A History recipe resolved against the inventory, whose rows come in the client's order: its crystal (the recipe's
        /// own, else the element's plain crystal, else any crystal of the element held) and its ingredients. Retail takes each
        /// ingredient from its stacks in list order, one grid slot per stack, passing over stacks priced in the bazaar, and
        /// gives every item it lacks a slot of its own with a red X (zinc oxide's three ore from stacks of 2, 2 and 4 showed
        /// 2 and 1; with one ore beside a priced stack of 5, 1 and two X; local LSB, 2026-12-19, #1412).
        /// </summary>
        public static (StockUiSynthesisCrystal Crystal, StockUiSynthesisSlot?[] Slots) Resolve(List<StockUiItemRow> inventoryRows, InventoryState? inventory,
            SynthesisHistoryEntry recipe)
        {
            ArgumentNullException.ThrowIfNull(recipe);
            var free = inventoryRows.FindAll(row => !row.Equipped && !IsInBazaar(inventory, row));
            int element = ElementOf(recipe.CrystalItemId);
            int crystalRow = free.FindIndex(row => row.ItemId == recipe.CrystalItemId);
            if (crystalRow < 0 && element >= 0) crystalRow = free.FindIndex(row => row.ItemId == BaseCrystal(element));
            if (crystalRow < 0 && element >= 0) crystalRow = free.FindIndex(row => ElementOf(row.ItemId) == element);
            var crystal = new StockUiSynthesisCrystal(recipe.CrystalItemId, 0);
            if (crystalRow >= 0)
            {
                crystal = new StockUiSynthesisCrystal(free[crystalRow].ItemId, free[crystalRow].Slot);
                free.RemoveAt(crystalRow);
            }

            var slots = new StockUiSynthesisSlot?[SlotCount];
            int next = 0;
            foreach (var ingredient in recipe.Ingredients)
            {
                uint need = ingredient.Count;
                foreach (var row in free)
                {
                    if (need == 0 || next >= SlotCount) break;
                    if (row.ItemId != ingredient.ItemId) continue;
                    uint take = Math.Min(need, row.Count);
                    slots[next++] = new StockUiSynthesisSlot(row.ItemId, take, row.Slot);
                    need -= take;
                }
                for (; need > 0 && next < SlotCount; need--) slots[next++] = new StockUiSynthesisSlot(ingredient.ItemId, 1, 0);
            }
            return (crystal, slots);
        }

        /// <summary>
        /// The History list's rows: each recipe's result, its name and icon (no count); a recipe that has only broken (its result
        /// not known to the client) shows its first ingredient (PROVISIONAL: what retail shows for it is not captured).
        /// </summary>
        public static List<StockUiItemRow> HistoryRows(IReadOnlyList<SynthesisHistoryEntry> entries, Func<ushort, ItemRecord?>? lookup)
        {
            var rows = new List<StockUiItemRow>(entries.Count);
            foreach (var e in entries)
            {
                ushort shown = e.ResultItemId != 0 ? e.ResultItemId : e.Ingredients.Count > 0 ? e.Ingredients[0].ItemId : e.CrystalItemId;
                var record = StockUiShop.Lookup(lookup, shown);
                rows.Add(new StockUiItemRow(shown, record.Name, 1, ContainerId.Inventory, 0, 1));
            }
            return rows;
        }
    }
}
