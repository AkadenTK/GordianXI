// tests/Gordian.Core.Tests/World/MogHouseFurnitureTests.cs
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources.Models;
using Gordian.Core.Resources.Tables;
using Gordian.Core.World;
using Gordian.Core.World.Collision;
using Xunit;

namespace Gordian.Core.Tests.World
{
    /// <summary>The Mog House furniture (#93): placements from the Mog Safes' extra data, the layout grid, C2S 0x0FB, S2C 0x02E / 0x0FA events.</summary>
    public class MogHouseFurnitureTests
    {
        private const ushort SimpleBed = 2, BrassFlowerpot = 217, HumeMannequin = 256, Chestnut = 639;

        private static readonly Dictionary<ushort, ItemRecord> Records = new()
        {
            [SimpleBed] = new ItemRecord { ItemId = SimpleBed, Name = "Simple Bed", ItemType = MogHouseFurniture.FurnishingItemType },
            [BrassFlowerpot] = new ItemRecord { ItemId = BrassFlowerpot, Name = "Brass Flowerpot", ItemType = MogHouseFurniture.FlowerpotItemType },
            [HumeMannequin] = new ItemRecord { ItemId = HumeMannequin, Name = "H Mannequin", ItemType = MogHouseFurniture.MannequinItemType },
            [Chestnut] = new ItemRecord { ItemId = Chestnut, Name = "Ronfaure Chestnut", ItemType = 1 },
        };

        /// <summary>LandSandBoat's furniture extra data: byte 1 bit 0 second floor, bit 6 placed; x +6, level +7, row +8, rotation +9.</summary>
        internal static byte[] FurnitureExt(bool installed, bool secondFloor, byte x, byte level, byte z, byte rotation)
        {
            var ext = new byte[24];
            ext[1] = (byte)((installed ? 0x40 : 0) | (secondFloor ? 0x01 : 0));
            ext[6] = x;
            ext[7] = level;
            ext[8] = z;
            ext[9] = rotation;
            return ext;
        }

        [Fact]
        public void Placement_ReadsTheExtraData()
        {
            var item = new InventoryItem(SimpleBed, 1, 4, ContainerId.MogSafe, 0, ItemLockFlag.Normal, FurnitureExt(true, false, 2, 0, 21, 3));
            var p = FurniturePlacement.Read(item);
            Assert.True(p.Installed);
            Assert.False(p.SecondFloor);
            Assert.Equal((2, 0, 21, 3), (p.X, p.Level, p.Z, p.Rotation));
            Assert.Equal((ContainerId.MogSafe, (byte)4, SimpleBed), (p.Container, p.Slot, p.ItemId));

            var bare = FurniturePlacement.Read(new InventoryItem(SimpleBed, 1, 5, ContainerId.MogSafe2, 0, ItemLockFlag.Normal));
            Assert.False(bare.Installed);
        }

        [Fact]
        public void MannequinGear_ReadsTheStorageSlots()
        {
            var ext = FurnitureExt(true, false, 1, 0, 1, 0);
            for (int i = 0; i < 8; i++) ext[10 + i] = (byte)(i == 3 ? 7 : 0);
            ext[18] = 2;
            ext[19] = 1;
            var gear = MannequinGear.Read(new InventoryItem(HumeMannequin, 1, 1, ContainerId.MogSafe, 0, ItemLockFlag.Normal, ext));
            Assert.Equal(7, gear.Head);
            Assert.Equal(7, gear[3]);
            Assert.Equal(0, gear[0]);
            Assert.Equal((2, 1), (gear.Race, gear.Pose));
        }

        [Theory]
        [InlineData(0, 0, false, true)]
        [InlineData(5, 17, false, true)]
        [InlineData(6, 17, false, false)] // the block in front of the door
        [InlineData(13, 0, false, false)]
        [InlineData(13, 18, false, true)]
        [InlineData(19, 23, false, true)]
        [InlineData(19, 24, false, false)]
        [InlineData(10, 5, true, true)]   // the second floor has no block
        [InlineData(19, 25, true, true)]
        [InlineData(20, 0, true, false)]
        public void Grid_MatchesTheFloors(int x, int z, bool secondFloor, bool usable) =>
            Assert.Equal(usable, MogHouseFurniture.IsFloorCell(x, z, secondFloor));

        [Fact]
        public void Snapshot_ListsTheFurnishingsOfBothSafes()
        {
            var inv = new InventoryState();
            inv.SetItemAttributes(ContainerId.MogSafe, 3, SimpleBed, 1, 0, ItemLockFlag.Normal, FurnitureExt(true, false, 1, 0, 20, 0));
            inv.SetItemAttributes(ContainerId.MogSafe, 1, Chestnut, 5, 0, ItemLockFlag.Normal, ReadOnlySpan<byte>.Empty);
            inv.SetItemAttributes(ContainerId.MogSafe2, 2, BrassFlowerpot, 1, 0, ItemLockFlag.Normal, FurnitureExt(false, false, 0, 0, 0, 0));
            inv.SetItemAttributes(ContainerId.MogSafe, 2, HumeMannequin, 1, 0, ItemLockFlag.Normal, FurnitureExt(true, false, 3, 0, 20, 1));

            var list = MogHouseFurniture.Snapshot(inv, id => Records.TryGetValue(id, out var r) ? r : null);
            Assert.Equal(new[] { HumeMannequin, SimpleBed, BrassFlowerpot }, list.ConvertAll(p => p.ItemId));
            Assert.Empty(MogHouseFurniture.Snapshot(inv, null));
            Assert.True(MogHouseFurniture.IsMannequin(HumeMannequin));
            Assert.False(MogHouseFurniture.IsMannequin(SimpleBed));
        }

        [Fact]
        public void FurnitureTable_ReadsItsRecords_AndTheModelFileRuns()
        {
            // A container of one 0x59 section: the walker's 16-byte header, a record for a 4 x 6 bed and an empty one.
            var table = new byte[16];
            Array.Copy(new byte[] { 0, 0, 2, 0, 4, 6, 70, 0 }, table, 8);
            Array.Copy(new byte[] { 0, 0, 3, 0, 0, 0, 0, 0 }, 0, table, 8, 8);
            var dat = new byte[16 + 16 + 16];
            uint size = (uint)((16 + 16) / 16);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(dat.AsSpan(4), 0x59u | (size << 7));
            Array.Copy(table, 0, dat, 16, 16);
            var parsed = FurnitureTable.Parse(dat);
            Assert.Single(parsed);
            Assert.Equal(new FurnitureInfo(FurnitureFlags.Floor, 4, 6, 70), parsed[2]);

            Assert.Equal(32929, FurnitureTable.ModelFileId(2));
            Assert.Equal(0, FurnitureTable.ModelFileId(256)); // mannequins
            Assert.Equal(51464, FurnitureTable.ModelFileId(281));
            Assert.Equal(62825, FurnitureTable.ModelFileId(3598));
        }

        [Fact]
        public void RetailFurniture_MatchesTheTableAndItsMesh()
        {
            string game = RetailData.SkipIfMissing();
            var rm = new Gordian.Core.Resources.ResourceManager(game);
            rm.InitializeFileTable();
            Assert.Equal(new FurnitureInfo(FurnitureFlags.Floor, 4, 6, 70), rm.GetFurnitureInfo(SimpleBed));
            Assert.Equal(FurnitureFlags.Wall, rm.GetFurnitureInfo(181)!.Value.Flags); // San d'Orian Flag
            Assert.Null(rm.GetFurnitureInfo(4096));
            var bed = rm.TryLoadFurnitureModel(SimpleBed);
            Assert.NotNull(bed);
            Assert.StartsWith("m_bed_02", bed!.Meshes[0].Name);
            Assert.NotEmpty(bed.Textures);
            Assert.Null(rm.TryLoadFurnitureModel(HumeMannequin));
        }

        [Fact]
        public void WallSlots_AreWalkedByPlace()
        {
            // East: 0 north, 1 south. West: 2 south, 3 middle, 4 north (retail 0x0FA, 2026-11-07: slot 1 on the east wall's south end).
            Assert.Equal(1, MogHouseFurniture.WallSlotToward(0, 0, -1));
            Assert.Equal(0, MogHouseFurniture.WallSlotToward(0, 0, 1));
            Assert.Equal(4, MogHouseFurniture.WallSlotToward(0, -1, 0));
            Assert.Equal(2, MogHouseFurniture.WallSlotToward(1, -1, 0));
            Assert.Equal(1, MogHouseFurniture.WallSlotToward(2, 1, 0));
            Assert.Equal(2, MogHouseFurniture.WallSlotToward(2, -1, 0));
            Assert.Equal(3, MogHouseFurniture.WallSlotToward(2, 0, 1));
            Assert.Equal(4, MogHouseFurniture.WallSlotToward(3, 0, 1));
        }

        [Fact]
        public void Placement_PutsTheMeshAtTheFootprintsMiddle()
        {
            var bed = new FurnitureInfo(FurnitureFlags.Floor, 4, 6, 70);
            // The room's middle is the grid's: (10, 12) on the first floor. x runs east, display x west.
            var at = MogHouseFurniture.FloorTransform(bed, 8, 9, 0, 0, false).Translation;
            Assert.Equal(0f, at.X, 3);
            Assert.Equal(0f, at.Z, 3);
            // Turned, the footprint is 6 x 4 and level 10 is a yalm up.
            at = MogHouseFurniture.FloorTransform(bed, 0, 0, 10, 1, false).Translation;
            Assert.Equal(6f - 3 * 0.6f, at.X, 3);
            Assert.Equal(1f, at.Y, 3);
            Assert.Equal(-7.2f + 2 * 0.6f, at.Z, 3);
            Assert.Equal((6, 4), MogHouseFurniture.Footprint(bed, 3));

            // The second floor's rows run 26, so its grid starts further south.
            Assert.Equal(-7.8f, MogHouseFurniture.CellCorner(0, 0, true).Z, 3);
            Assert.NotNull(MogHouseFurniture.WallTransform(4, false));
            Assert.Null(MogHouseFurniture.WallTransform(5, false));
            Assert.Null(MogHouseFurniture.WallTransform(0, true));
        }

        [Fact]
        public void C2S_0x0FB_BankIn_Builds()
        {
            byte[] p = ProgressionPacketBuilder.BuildMyRoomBankIn(SimpleBed, 9, (byte)ContainerId.MogSafe2, 5);
            Assert.Equal(8, p.Length);
            Assert.Equal(0x0FB | (2 << 9), p[0] | (p[1] << 8));
            Assert.Equal(5, p[2] | (p[3] << 8));
            Assert.Equal(SimpleBed, p[4] | (p[5] << 8));
            Assert.Equal(9, p[6]);
            Assert.Equal((byte)ContainerId.MogSafe2, p[7]);
        }

        [Fact]
        public async Task Module_RaisesTheMoogleMenuAndOperationEvents_AndSendsBankIn()
        {
            var state = new ProgressionState();
            var sent = new List<byte[]>();
            var module = new ProgressionPacketModule(state, new LocalPlayerState(), (m, _) => { sent.Add(m.ToArray()); return Task.CompletedTask; });
            var dispatcher = new PacketDispatcher();
            module.Register(dispatcher);
            int menus = 0;
            MyRoomOperationInfo? op = null;
            state.MogMenuOpened += () => menus++;
            state.MyRoomOperationReceived += o => op = o;

            Assert.True(dispatcher.Dispatch(new PacketHeader(0x02E, 4, 1), ReadOnlySpan<byte>.Empty));
            Assert.Equal(1, menus);
            Assert.True(state.MogMenuPending);

            var payload = new byte[12];
            payload[0] = (byte)SimpleBed;
            payload[2] = (byte)MyRoomOperationResult.Layout;
            payload[6] = 3;
            payload[7] = (byte)ContainerId.MogSafe;
            Assert.True(dispatcher.Dispatch(new PacketHeader(0x0FA, 16, 2), payload));
            Assert.Equal(new MyRoomOperationInfo(SimpleBed, MyRoomOperationResult.Layout, 3, ContainerId.MogSafe), op);

            await module.SendMyRoomBankInAsync(SimpleBed, 3, ContainerId.MogSafe);
            Assert.Equal(0x0FB, sent[^1][0] | ((sent[^1][1] & 1) << 8));
        }
    
        /// <summary>
        /// A zone-in empties the Mog Safes (#509): the server resends them, and on a visit with the host's pieces at slots 1-N,
        /// so a slot it does not resend must not keep the last zone's piece. Other containers are left alone.
        /// </summary>
        [Fact]
        public void ZoneIn_EmptiesTheMogSafes_AndTheirMannequinLooks()
        {
            var inv = new InventoryState();
            inv.SetItemAttributes(ContainerId.MogSafe, 3, SimpleBed, 1, 0, ItemLockFlag.Normal, FurnitureExt(true, false, 1, 0, 20, 0));
            inv.SetItemAttributes(ContainerId.MogSafe2, 2, BrassFlowerpot, 1, 0, ItemLockFlag.Normal, FurnitureExt(true, false, 0, 0, 0, 0));
            inv.SetItemAttributes(ContainerId.Inventory, 1, Chestnut, 5, 0, ItemLockFlag.Normal, ReadOnlySpan<byte>.Empty);
            inv.SetMannequinLook(ContainerId.MogSafe, 4, new MannequinLook(1, 2, 3, 4, 5, 6, 7, 8, 1, 0));
            var removed = new List<(ContainerId, byte)>();
            inv.ItemChanged += (container, slot, item) => { if (item == null) removed.Add((container, slot)); };

            inv.ClearMogSafesForZoneIn();

            Assert.Empty(inv.SnapshotItems(ContainerId.MogSafe));
            Assert.Empty(inv.SnapshotItems(ContainerId.MogSafe2));
            Assert.Single(inv.SnapshotItems(ContainerId.Inventory));
            Assert.Null(inv.GetMannequinLook(ContainerId.MogSafe, 4));
            Assert.Equal(new[] { (ContainerId.MogSafe, (byte)3), (ContainerId.MogSafe2, (byte)2) }, removed);
        }

        private static FurniturePlacement Piece(ushort itemId, byte x, byte z, byte rotation = 0, byte level = 0, bool installed = true, bool secondFloor = false) =>
            new(ContainerId.MogSafe, 1, itemId, installed, secondFloor, x, level, z, rotation);

        private static readonly Dictionary<ushort, FurnitureInfo> Infos = new()
        {
            [SimpleBed] = new FurnitureInfo(FurnitureFlags.Floor, 4, 6, 120),
            [BrassFlowerpot] = new FurnitureInfo(FurnitureFlags.OnTable | FurnitureFlags.Flowerpot, 1, 1, 30),
            [900] = new FurnitureInfo(FurnitureFlags.Wall, 2, 1, 100),
        };

        private static FurnitureInfo? InfoOf(ushort id) => Infos.TryGetValue(id, out var info) ? info : null;

        /// <summary>A placed floor piece is a closed box over its footprint (#509); wall pieces, stacked and unplaced ones are not.</summary>
        [Fact]
        public void Collision_IsABoxOverEachPlacedFloorPiece()
        {
            var pieces = new[]
            {
                Piece(SimpleBed, 0, 18),
                Piece(SimpleBed, 14, 18, installed: false),
                Piece(SimpleBed, 14, 18, secondFloor: true),
                Piece(BrassFlowerpot, 1, 19, level: 12),
                Piece(900, 2, 0),
            };
            var triangles = MogHouseFurniture.CollisionTriangles(pieces, InfoOf, secondFloor: false, cameraCollides: true);
            Assert.Equal(10, triangles.Count); // four sides and a lid, two triangles each

            var (x0, z0) = MogHouseFurniture.CellCorner(0, 18, false);
            var (x1, z1) = MogHouseFurniture.CellCorner(4, 24, false);
            foreach (var t in triangles)
            {
                foreach (var v in new[] { t.A, t.B, t.C })
                {
                    Assert.InRange(v.X, x0 - 1e-4f, x1 + 1e-4f);
                    Assert.InRange(v.Z, z0 - 1e-4f, z1 + 1e-4f);
                    Assert.InRange(v.Y, -1.2f - 1e-4f, 1e-4f);
                }
                Assert.False(t.CameraTransparent);
            }
            Assert.Equal(8, triangles.FindAll(t => t.IsWall).Count);

            // A quarter turn swaps the footprint.
            var turned = MogHouseFurniture.CollisionTriangles(new[] { Piece(SimpleBed, 0, 18, rotation: 1) }, InfoOf, false, true);
            var (_, tz1) = MogHouseFurniture.CellCorner(6, 22, false);
            Assert.Contains(turned, t => MathF.Abs(t.A.Z - tz1) < 1e-4f || MathF.Abs(t.B.Z - tz1) < 1e-4f || MathF.Abs(t.C.Z - tz1) < 1e-4f);

            // Config's "Furniture Camera Collision" off: the camera passes through, the walls still block.
            Assert.All(MogHouseFurniture.CollisionTriangles(pieces, InfoOf, false, cameraCollides: false), t => Assert.True(t.CameraTransparent));
        }

        /// <summary>
        /// The world reads the room's mesh with the furniture added (#509), whichever comes first, keeping the room's door;
        /// the player is stopped at the bed and the camera's ray meets it.
        /// </summary>
        [Fact]
        public void World_AddsTheFurnitureToTheRoomsCollision()
        {
            var floor = new List<CollisionTriangle>
            {
                new(new Vector3(-10, 0, -10), new Vector3(10, 0, -10), new Vector3(10, 0, 10), -Vector3.UnitY, false, CollisionTerrain.Wood, false),
                new(new Vector3(-10, 0, -10), new Vector3(10, 0, 10), new Vector3(-10, 0, 10), -Vector3.UnitY, false, CollisionTerrain.Wood, false),
            };
            var room = new ZoneCollisionMesh(floor);
            var world = new WorldState();
            var bed = MogHouseFurniture.CollisionTriangles(new[] { Piece(SimpleBed, 0, 18) }, InfoOf, false, true);

            // The furniture before the room's mesh, as at a zone-in.
            world.SetMogHouseFurnitureCollision(bed);
            Assert.Null(world.Collision);
            world.Collision = room;
            Assert.Equal(12, world.Collision!.TriangleCount);
            Assert.Same(room, world.ZoneCollision);
            Assert.Same(world.Collision, world.CollisionFor(room));

            // Walking east into the bed's west side stops short of it.
            var (bedWest, bedSouth) = MogHouseFurniture.CellCorner(0, 18, false);
            var (bedEast, bedNorth) = MogHouseFurniture.CellCorner(4, 24, false);
            float z = (bedSouth + bedNorth) / 2;
            var start = new Vector3(bedWest - 2f, 0f, z);
            var end = world.Collision.ResolveWalls(start, new Vector3(bedEast, 0f, z), 0.3f, 0.61f, 1.6f);
            Assert.True(end.X < bedWest, $"walked to {end.X}, the bed starts at {bedWest}");
            // The bed is lower than a body, so a ray from above it to the floor beside it is met by the lid.
            Assert.True(world.Collision.TryRaycast(new Vector3(bedWest + 0.3f, -3f, z), new Vector3(bedWest + 0.3f, 1f, z), true, out _));

            // No furniture: the room's own mesh again.
            world.SetMogHouseFurnitureCollision(Array.Empty<CollisionTriangle>());
            Assert.Same(room, world.Collision);
        }
}
}
