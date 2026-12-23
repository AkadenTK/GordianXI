// src/Gordian.Engine/Actions/PlayerActionService.EquipmentSets.cs
// Equipment sets and the style lock (#92): /equipset <n> (C2S 0x051), /lockstyleset <n> [echo] (C2S 0x053 Set) and the
// 0x053 Continue / Disable retail sends on zone-in and job change. Packet layouts referenced from XiPackets
// (https://github.com/atom0s/XiPackets), world/client 0x0051 and 0x0053, and LandSandBoat
// (https://github.com/LandSandBoat/server, src/map/packets/c2s/0x051_equipset_set.cpp, 0x053_lockstyle.cpp).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Gordian.Core.Diagnostics;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Engine.Ui;
using Gordian.Core.World;

namespace Gordian.Engine.Actions
{
    /// <summary>What the client knows of the server's style lock.</summary>
    public enum StyleLockStatus
    {
        /// <summary>Not known yet (after login, until a lock command or a style lock message).</summary>
        Unknown,
        On,
        Off,
    }

    public sealed partial class PlayerActionService
    {
        /// <summary>The character's equipment sets (<see cref="EquipmentSetStore"/>); the session sets the character's book.</summary>
        public EquipmentSetBook EquipmentSets { get; set; } = new();

        private volatile StyleLockStatus _styleLock = StyleLockStatus.Unknown;

        /// <summary>
        /// The style lock as the client last learned it: from the lock commands it sent and from the server's style lock
        /// messages (S2C 0x009 <c>MsgStd</c> 267 / 269 on, 268 / 270 off).
        /// </summary>
        public StyleLockStatus StyleLock => _styleLock;

        /// <summary>The style lock messages (LandSandBoat <c>MsgStd</c> StyleLockOn 267, StyleLockOff 268, StyleLockIsOn 269, StyleLockIsOff 270).</summary>
        public const ushort StyleLockOnMessage = 267, StyleLockOffMessage = 268, StyleLockIsOnMessage = 269, StyleLockIsOffMessage = 270;

        /// <summary>A system message (S2C 0x009) arrived: the style lock messages tell whether the lock is on.</summary>
        public void NoteSystemMessage(ushort messageId)
        {
            switch (messageId)
            {
                case StyleLockOnMessage:
                case StyleLockIsOnMessage:
                    _styleLock = StyleLockStatus.On;
                    break;
                case StyleLockOffMessage:
                case StyleLockIsOffMessage:
                    _styleLock = StyleLockStatus.Off;
                    break;
            }
        }

        /// <summary>
        /// How long after a style lock change the client refuses the next one: <c>/lockstyle on</c> and <c>off</c>,
        /// <c>/lockstyleset</c>, the Equipment Sets' Style Lock and Config's (Misc. 3) share it, <c>/lockstyle</c> alone is free.
        /// PROVISIONAL: retail on local LSB, 2026-12-21 (#1480), took the next one 8.8, 9.0 and 9.7 s after the last and refused
        /// others up to about 9.5 s after.
        /// </summary>
        internal static readonly TimeSpan StyleLockWait = TimeSpan.FromSeconds(9);

        /// <summary>Retail's line for a style lock change inside <see cref="StyleLockWait"/>, in the error pink.</summary>
        internal const string StyleLockWaitText = "You must wait longer before repeating that action.";

        /// <summary>The clock <see cref="StyleLockWait"/> runs on (tests replace it).</summary>
        internal Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

        /// <summary>When the style lock can be changed again (UTC).</summary>
        public DateTime StyleLockReadyUtc { get; private set; }

        /// <summary>The refusal of a style lock change inside <see cref="StyleLockWait"/>, logged with the time left; null when it may go out.</summary>
        private PlayerActionResult? RefuseWhileStyleLockWaits(ChatCommandResultKind kind)
        {
            var left = StyleLockReadyUtc - UtcNow();
            if (left <= TimeSpan.Zero) return null;
            GordianLog.Info(LogCategories.Lockstyle, $"{kind} refused: {left.TotalSeconds:F1} s left of the style lock's wait.");
            return PlayerActionResult.Warn(StyleLockWaitText, kind);
        }

        /// <summary>A lock command was sent: Enable and Set turn the lock on, Disable off (the server's message confirms it).</summary>
        private void NoteStyleLockSent(LockstyleMode mode)
        {
            if (mode is LockstyleMode.Enable or LockstyleMode.Set or LockstyleMode.Disable) StyleLockReadyUtc = UtcNow() + StyleLockWait;
            if (mode is LockstyleMode.Enable or LockstyleMode.Set) _styleLock = StyleLockStatus.On;
            else if (mode == LockstyleMode.Disable) _styleLock = StyleLockStatus.Off;
        }

        /// <summary>
        /// A zone-in completed. Retail sends C2S 0x053 Continue while the style lock is on and Disable while it is off
        /// (XiPackets world/client/0x0053). After login the state is not known yet, so nothing is sent then (LandSandBoat
        /// keeps the lock in the character's row across logins; PROVISIONAL: what retail sends at login).
        /// </summary>
        public async Task OnZoneInAsync()
        {
            var mode = _styleLock switch
            {
                StyleLockStatus.On => LockstyleMode.Continue,
                StyleLockStatus.Off => LockstyleMode.Disable,
                _ => (LockstyleMode?)null,
            };
            if (mode is not { } m || InventoryModule is not { } module) return;
            GordianLog.Info(LogCategories.Lockstyle, $"Zone-in: style lock {_styleLock}, sending 0x053 {m}.");
            await module.SetLockstyleAsync(m).ConfigureAwait(false);
        }

        private (JobId Main, JobId Sub)? _lastJobs;

        /// <summary>
        /// The local player's jobs as the server last reported them; a change of main or support job sends C2S 0x053 Disable,
        /// as retail does when changing jobs (XiPackets world/client/0x0053; LandSandBoat's 0x100 handler also clears the lock).
        /// The first report after login only records the jobs.
        /// </summary>
        public async Task OnJobsReportedAsync(JobId main, JobId sub)
        {
            if (main == JobId.None) return;
            var before = _lastJobs;
            _lastJobs = (main, sub);
            if (before is not { } previous || (previous.Main == main && (previous.Sub == sub || sub == JobId.None || previous.Sub == JobId.None))) return;
            _styleLock = StyleLockStatus.Off;
            if (InventoryModule is not { } module) return;
            GordianLog.Info(LogCategories.Lockstyle, $"Job change {previous.Main}/{previous.Sub} -> {main}/{sub}: sending 0x053 Disable.");
            await module.SetLockstyleAsync(LockstyleMode.Disable).ConfigureAwait(false);
        }

        private const string EquipsetUsage = "Usage: /equipset <1-200> - Equip an equipment set (Macros > Edit Equip. Set).";
        private const string LockstyleSetUsage = "Usage: /lockstyleset [<1-200> [echo]] - Lock your appearance to an equipment set; without a number, to what you are wearing.";

        /// <summary>
        /// <c>/lockstyleset</c>: without a set number retail sends C2S 0x053 mode Enable (as <c>/lockstyle on</c>); with one,
        /// mode Set with the set's slots that show (<see cref="LockstyleItems"/>), and <c>echo</c> sets Flags bit 0
        /// (XiPackets world/client/0x0053) and prints "Appearance locked to equipment set 3.". A set with nothing in those slots
        /// sends and prints nothing (retail on local LSB, 2026-12-23, #1579: a set of one ring; an empty set, see <see cref="EquipsetAsync(string)"/>).
        /// </summary>
        public async Task<PlayerActionResult> LockstyleSetAsync(string args)
        {
            string[] words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return await LockstyleAsync("on").ConfigureAwait(false);
            if (!TryParseSetNumber(words[0], out int number) || words.Length > 2
                || (words.Length == 2 && !words[1].Equals("echo", StringComparison.OrdinalIgnoreCase)))
            {
                return PlayerActionResult.CommandError(ChatCommandResultKind.LockstyleSet); // retail: /lockstyleset foo (#1064)
            }
            return await LockstyleSetAsync(number, words.Length == 2).ConfigureAwait(false);
        }

        /// <summary>Locks the appearance to equipment set <paramref name="number"/> (C2S 0x053 Set).</summary>
        public async Task<PlayerActionResult> LockstyleSetAsync(int number, bool echo = false)
        {
            if (!EquipmentSetBook.IsValidNumber(number)) return PlayerActionResult.CommandError(ChatCommandResultKind.LockstyleSet);
            var set = EquipmentSets.Get(number);
            var items = LockstyleItems(set);
            if (items.Length == 0)
            {
                GordianLog.Info(LogCategories.Lockstyle, $"Style lock to set {number} not sent: the set has nothing that shows.");
                return PlayerActionResult.Ok(string.Empty, ChatCommandResultKind.LockstyleSet);
            }
            if (RefuseWhileStyleLockWaits(ChatCommandResultKind.LockstyleSet) is { } refused) return refused;
            var module = InventoryModule;
            if (module == null) return PlayerActionResult.Fail("Style lock is unavailable: no inventory module.", ChatCommandResultKind.LockstyleSet);

            GordianLog.Info(LogCategories.Lockstyle, $"/lockstyleset {number} ({set.Name}){(echo ? " echo" : string.Empty)}: 0x053 Set.");
            await module.SetLockstyleAsync(LockstyleMode.Set, echo, items).ConfigureAwait(false);
            NoteStyleLockSent(LockstyleMode.Set);
            return PlayerActionResult.Ok(
                echo ? Menus.EquipSetText(StockUiEquipSets.StyleLockedText, StockUiEquipSets.StyleLockedFallback, number) : string.Empty,
                ChatCommandResultKind.LockstyleSet);
        }

        /// <summary>
        /// <c>/equipset &lt;n&gt;</c>: equips set <paramref name="args"/> with C2S 0x051, one entry per slot holding an item or a
        /// "Remove piece" mark (index 0, which LandSandBoat's <c>EquipItem</c> takes as unequip). Each item is looked for where
        /// the set recorded it, else anywhere it can be worn from (<see cref="EquipsetEntries"/>). Items not found are left out without a line, and an empty set
        /// sends and prints nothing (retail on local LSB, 2026-12-22, #1480). Retail gives its command error for an empty set only
        /// while the character has never opened that page of twenty in the set list; GordianXI has every set from the start.
        /// </summary>
        public async Task<PlayerActionResult> EquipsetAsync(string args)
        {
            string[] words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // Retail: /equipset alone, /equipset foo and /equipset 999 are its command error (#1064).
            if (words.Length != 1 || !TryParseSetNumber(words[0], out int number)) return PlayerActionResult.CommandError(ChatCommandResultKind.Equipset);
            return await EquipsetAsync(number).ConfigureAwait(false);
        }

        /// <summary>Equips equipment set <paramref name="number"/> (C2S 0x051).</summary>
        public async Task<PlayerActionResult> EquipsetAsync(int number)
        {
            if (!EquipmentSetBook.IsValidNumber(number)) return PlayerActionResult.CommandError(ChatCommandResultKind.Equipset);
            var set = EquipmentSets.Get(number);
            if (set.IsEmpty)
            {
                GordianLog.Info(LogCategories.Equipset, $"/equipset {number} not sent: the set is empty.");
                return PlayerActionResult.Ok(string.Empty, ChatCommandResultKind.Equipset);
            }
            if (InventoryModule == null) return PlayerActionResult.Fail("Equipment sets are unavailable: no inventory module.", ChatCommandResultKind.Equipset);
            await SendEquipsetAsync(number).ConfigureAwait(false);
            return PlayerActionResult.Ok(string.Empty, ChatCommandResultKind.Equipset);
        }

        /// <summary>
        /// Sends C2S 0x051 for equipment set <paramref name="number"/> and returns the ids of its items that were not found
        /// where gear can be worn from, which only the Equipment Sets window names (#1480). A set with nothing to change sends nothing.
        /// </summary>
        public async Task<IReadOnlyList<ushort>> SendEquipsetAsync(int number)
        {
            var module = InventoryModule ?? throw new InvalidOperationException("no inventory module");
            var set = EquipmentSets.Get(number);
            var (entries, missing) = EquipsetEntries(set, module.State);
            if (entries.Count > 0)
            {
                GordianLog.Info(LogCategories.Equipset, $"/equipset {number} ({set.Name}): 0x051 with {entries.Count} slot(s).");
                await module.EquipSetAsync(entries.ToArray()).ConfigureAwait(false);
            }
            if (missing.Count > 0)
            {
                GordianLog.Info(LogCategories.Equipset, $"Set {number} ({set.Name}): left out, not in the Inventory or a Mog Wardrobe: {string.Join(", ", missing)}.");
            }
            return missing;
        }

        private static bool TryParseSetNumber(string word, out int number) =>
            int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out number) && EquipmentSetBook.IsValidNumber(number);

        /// <summary>
        /// Whether gear can be worn from a container: the Inventory, and the Mog Wardrobes the character has
        /// (<see cref="StockUiItems.IsAvailable"/>), as LandSandBoat's <c>0x051_equipset_set.cpp</c> allows. The client isn't told
        /// of a server that also allows the Satchel, Sack and Case.
        /// </summary>
        private static bool CanWearFrom(InventoryState inventory, ContainerId container) =>
            container == ContainerId.Inventory
            || (StockUiItems.EquipStorageButtonOf(container) > 0 && StockUiItems.IsAvailable(inventory, container));

        /// <summary>
        /// The C2S 0x051 entries for a set, and the ids of the items not found where gear can be worn from
        /// (<see cref="CanWearFrom"/>), wherever else they are held: LandSandBoat refuses the whole packet over one entry in
        /// another container. The pieces still where the set recorded them are placed first; each other piece then takes the
        /// first such item no slot has taken. Retail on local LSB, 2026-12-23 (#1579): a helm recorded in the Mog Case was left
        /// out, a ring recorded there went on from the Inventory, but not when the set's other ring slot had recorded that one.
        /// </summary>
        public static (List<(byte Slot, EquipSlotId EquipSlot, ContainerId Container)> Entries, List<ushort> Missing) EquipsetEntries(EquipmentSet set, InventoryState? inventory)
        {
            var places = new (ContainerId Container, byte Index)?[EquipmentSet.SlotCount];
            var taken = new HashSet<(ContainerId, byte)>();
            for (int i = 0; i < EquipmentSet.SlotCount; i++)
            {
                var piece = set.Pieces[i];
                if (piece.HasItem && IsWhereRecorded(piece, inventory) && taken.Add((piece.Container, piece.Index))) places[i] = (piece.Container, piece.Index);
            }

            var entries = new List<(byte, EquipSlotId, ContainerId)>();
            var missing = new List<ushort>();
            for (int i = 0; i < EquipmentSet.SlotCount; i++)
            {
                var piece = set.Pieces[i];
                var slot = (EquipSlotId)i;
                if (piece.Kind == EquipmentSetPieceKind.Remove)
                {
                    entries.Add((0, slot, ContainerId.Inventory));
                }
                else if (piece.HasItem)
                {
                    if ((places[i] ?? FindElsewhere(piece.ItemId, inventory, taken)) is { } at)
                    {
                        taken.Add(at);
                        entries.Add((at.Index, slot, at.Container));
                    }
                    else
                    {
                        missing.Add(piece.ItemId);
                    }
                }
            }
            return (entries, missing);
        }

        /// <summary>Whether a set's item is still where the set recorded it, and can be worn from there.</summary>
        private static bool IsWhereRecorded(EquipmentSetPiece piece, InventoryState? inventory) =>
            inventory != null && CanWearFrom(inventory, piece.Container)
            && inventory.TryGetItem(piece.Container, piece.Index, out var at) && at.ItemId == piece.ItemId;

        /// <summary>The first <paramref name="itemId"/> gear can be worn from that no slot of the set has taken, or null.</summary>
        private static (ContainerId Container, byte Index)? FindElsewhere(ushort itemId, InventoryState? inventory, HashSet<(ContainerId, byte)> taken)
        {
            if (inventory == null) return null;
            foreach (var container in StockUiItems.EquippableContainers)
            {
                if (!CanWearFrom(inventory, container)) continue;
                foreach (var item in inventory.SnapshotItems(container))
                {
                    if (item.ItemId == itemId && !taken.Contains((container, item.Slot))) return (container, item.Slot);
                }
            }
            return null;
        }

        /// <summary>
        /// The C2S 0x053 Set items for a set, as retail sends them (local LSB, 2026-12-23, #1579): the slots that show (Main to
        /// Feet) in slot order, each item with the container and index the set recorded, wherever it is now (LandSandBoat checks
        /// ownership by item id); a "Remove piece" slot has item 0, and a "Keep same piece" slot is left out.
        /// </summary>
        public static (byte Slot, EquipSlotId EquipSlot, ContainerId Container, ushort ItemId)[] LockstyleItems(EquipmentSet set)
        {
            var items = new List<(byte, EquipSlotId, ContainerId, ushort)>();
            for (int i = 0; i <= (int)EquipSlotId.Feet; i++)
            {
                var piece = set.Pieces[i];
                var slot = (EquipSlotId)i;
                if (piece.HasItem) items.Add((piece.Index, slot, piece.Container, piece.ItemId));
                else if (piece.Kind == EquipmentSetPieceKind.Remove) items.Add((0, slot, ContainerId.Inventory, 0));
            }
            return items.ToArray();
        }
    }
}
