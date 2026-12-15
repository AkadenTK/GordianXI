// tests/Gordian.Core.Tests/World/InventoryStateLockTests.cs
using System;
using System.Threading;
using System.Threading.Tasks;
using Gordian.Core.Network.Packets;
using Gordian.Core.World;
using Xunit;

namespace Gordian.Core.Tests.World
{
    /// <summary>
    /// The container items are read under the inventory lock (#824): the network thread writes them while the UI and render
    /// threads read them, and an unlocked <see cref="System.Collections.Generic.Dictionary{TKey,TValue}"/> read during a write
    /// can throw or return garbage.
    /// </summary>
    public class InventoryStateLockTests
    {
        [Fact]
        public void TryGetItem_ReadsTheSlotOfTheNamedContainer()
        {
            var state = new InventoryState();
            state.SetItem(ContainerId.Wardrobe, 4, 12345, 1, ItemLockFlag.Normal);

            Assert.True(state.TryGetItem(ContainerId.Wardrobe, 4, out var item));
            Assert.Equal((ushort)12345, item.ItemId);
            Assert.False(state.TryGetItem(ContainerId.Inventory, 4, out var none));
            Assert.Null(none);
            Assert.False(state.TryGetItem((ContainerId)200, 4, out _));
        }

        [Fact]
        public void ItemCount_CountsTheOccupiedSlots()
        {
            var state = new InventoryState();
            state.SetItem(ContainerId.Inventory, 0, InventoryState.GilItemId, 500, ItemLockFlag.Normal);
            state.SetItem(ContainerId.Inventory, 1, 4096, 12, ItemLockFlag.Normal);
            state.SetItem(ContainerId.Inventory, 2, 4112, 1, ItemLockFlag.Normal);
            state.RemoveItem(ContainerId.Inventory, 2);

            Assert.Equal(2, state.ItemCount(ContainerId.Inventory));
            Assert.Equal(0, state.ItemCount(ContainerId.MogSatchel));
            Assert.Equal(0, state.ItemCount((ContainerId)200));
        }

        /// <summary>
        /// A write thread filling, moving and clearing slots while a read thread reads them through every locked read: no read
        /// throws, and every item read is whole (its slot and container are the ones asked for).
        /// </summary>
        [Fact]
        public async Task LockedReads_SurviveAWriteThread()
        {
            var state = new InventoryState();
            using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

            var writer = Task.Run(() =>
            {
                int round = 0;
                while (!stop.IsCancellationRequested)
                {
                    for (byte slot = 1; slot <= 80; slot++)
                    {
                        state.SetItem(ContainerId.Inventory, slot, (ushort)(4096 + slot), (uint)(round % 12 + 1), ItemLockFlag.Normal);
                    }
                    state.MoveItem(ContainerId.Inventory, 1, ContainerId.MogSatchel, 1, 1);
                    state.ClearContainer(ContainerId.Inventory);
                    state.ClearContainer(ContainerId.MogSatchel);
                    round++;
                }
            }, TestContext.Current.CancellationToken);

            var reader = Task.Run(() =>
            {
                long reads = 0;
                while (!stop.IsCancellationRequested)
                {
                    for (byte slot = 1; slot <= 80; slot++)
                    {
                        if (state.TryGetItem(ContainerId.Inventory, slot, out var item))
                        {
                            Assert.Equal(slot, item.Slot);
                            Assert.Equal(ContainerId.Inventory, item.Container);
                            reads++;
                        }
                    }
                    Assert.InRange(state.ItemCount(ContainerId.Inventory), 0, 80);
                    foreach (var item in state.SnapshotItems(ContainerId.Inventory)) Assert.Equal(ContainerId.Inventory, item.Container);
                }
                return reads;
            }, TestContext.Current.CancellationToken);

            await Task.WhenAll(writer, reader);
            Assert.True(await reader > 0, "the reader saw no items while the writer ran");
        }
    }
}
