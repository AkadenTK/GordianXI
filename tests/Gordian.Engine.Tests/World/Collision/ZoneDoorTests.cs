using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Gordian.Engine.Graphics;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Core.World;
using Gordian.Core.World.Collision;

namespace Gordian.Engine.Tests.World.Collision
{
    /// <summary>Zone doors (#15): decoders, the door animator, closed-door blocking and the Metalworks data.</summary>
    public class ZoneDoorTests
    {
        private static string GameDirectory => RetailData.GameDirectory ?? string.Empty;
        private readonly ITestOutputHelper _output;

        public ZoneDoorTests(ITestOutputHelper output) => _output = output;

        // Metalworks' _6l0 guild door: a 2.01 x 2.83 x 0.07 doorway turned 270 degrees (the leaves span world Z).
        private static readonly DoorBlocker GuildDoor = new("_6l0", new Vector3(-96.27f, 0.59f, -18.39f), 4.712389f, new Vector3(2.01f, 2.83f, 0.07f));

        private const float Radius = 0.53f, StepUp = 0.5f, BodyHeight = 1.6f;

        private static WorldState WorldWithDoor(byte status, byte eventStatus = 0)
        {
            var world = new WorldState { Collision = new ZoneCollisionMesh(Array.Empty<CollisionTriangle>()) { Doors = new[] { GuildDoor } } };
            world.UpsertEntity(new WorldEntity(0x0100F000, 0x100, EntityType.Door)
            {
                TransportId = "_6l0",
                AnimationState = status,
                EventStatus = eventStatus,
                IsSpawned = true,
            });
            return world;
        }

        [Fact]
        public void ZoneInteractionDecoder_ReadsTheRidEntries()
        {
            byte[] payload = new byte[0x20 + 16 + (2 * 0x40)];
            Encoding.ASCII.GetBytes("RID").CopyTo(payload, 0);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x10), 0x20);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x20), 2);
            void Entry(int index, string id, Vector3 center, float ry, Vector3 size)
            {
                var e = payload.AsSpan(0x30 + (index * 0x40), 0x40);
                BinaryPrimitives.WriteSingleLittleEndian(e, center.X);
                BinaryPrimitives.WriteSingleLittleEndian(e.Slice(4), center.Y);
                BinaryPrimitives.WriteSingleLittleEndian(e.Slice(8), center.Z);
                BinaryPrimitives.WriteSingleLittleEndian(e.Slice(0x10), ry);
                BinaryPrimitives.WriteSingleLittleEndian(e.Slice(0x18), size.X);
                BinaryPrimitives.WriteSingleLittleEndian(e.Slice(0x1C), size.Y);
                BinaryPrimitives.WriteSingleLittleEndian(e.Slice(0x20), size.Z);
                Encoding.ASCII.GetBytes(id).CopyTo(e.Slice(0x24));
            }
            Entry(0, "_6l0", new Vector3(-96.27f, 0.59f, -18.39f), 4.712f, new Vector3(2.01f, 2.83f, 0.07f));
            Entry(1, "@6l0", new Vector3(-56f, -13.1f, -12f), 0f, new Vector3(6f, 20f, 6f));
            BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x30 + 0x40 + 0x34), 3856); // the lift's two stops
            BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x30 + 0x40 + 0x36), 798);

            var records = ZoneInteractionDecoder.Decode(payload);
            Assert.Equal(2, records.Count);
            Assert.True(records[0].IsDoor);
            Assert.False(records[1].IsDoor);
            Assert.True(records[1].IsLift);
            Assert.False(records[0].TryGetLiftFloors(out _, out _));
            Assert.True(records[1].TryGetLiftFloors(out float floor0, out float floor1));
            Assert.Equal(1.9625f, floor0, 3);
            Assert.Equal(-9.983f, floor1, 3);
            Assert.Equal(new Vector3(2.01f, 2.83f, 0.07f), records[0].Size);
            var blocker = Assert.Single(ZoneDoors.CreateBlockers(records));
            Assert.Equal("_6l0", blocker.Id);

            Assert.Empty(ZoneInteractionDecoder.Decode(payload.AsSpan(0, 0x18))); // short
            payload[0] = (byte)'X';
            Assert.Empty(ZoneInteractionDecoder.Decode(payload)); // no magic
        }

        /// <summary>A one-entry RID payload.</summary>
        private static byte[] RidPayload(string id, short floor0 = 0, short floor1 = 0)
        {
            byte[] payload = new byte[0x20 + 16 + 0x40];
            Encoding.ASCII.GetBytes("RID").CopyTo(payload, 0);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x10), 0x20);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x20), 1);
            Encoding.ASCII.GetBytes(id).CopyTo(payload.AsSpan(0x30 + 0x24));
            BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x30 + 0x34), floor0);
            BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x30 + 0x36), floor1);
            return payload;
        }

        /// <summary>A DAT section: a 16-byte header (id, type | 16-byte units &lt;&lt; 7) and the padded payload.</summary>
        private static byte[] Section(string datId, byte type, byte[] payload)
        {
            int size = 16 + ((payload.Length + 15) & ~15);
            byte[] section = new byte[size];
            Encoding.ASCII.GetBytes(datId).CopyTo(section, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(section.AsSpan(4), (uint)type | ((uint)(size / 16) << 7));
            payload.CopyTo(section, 16);
            return section;
        }

        [Fact]
        public void ZoneInteractionDecoder_ReadsLiftsFromEveryTable_DoorsFromTheFirst()
        {
            // Metalworks keeps its doors in the first 0x36 table and its lifts in another (e237); a bad table in between is skipped.
            byte[] dat = Section("t_ba", 0x36, RidPayload("_6l0"))
                .Concat(Section("bad", 0x36, new byte[] { (byte)'X', 0, 0, 0 }))
                .Concat(Section("e237", 0x36, RidPayload("@6l0", 3856, 798)))
                .ToArray();

            Assert.Equal("_6l0", Assert.Single(ZoneInteractionDecoder.DecodeFromDat(dat)).Id);
            var all = ZoneInteractionDecoder.DecodeAllFromDat(dat);
            Assert.Equal(new[] { "_6l0", "@6l0" }, all.Select(r => r.Id));
            Assert.Equal((short)3856, all[1].LiftFloor0);
            Assert.Equal((short)798, all[1].LiftFloor1);

            Assert.Empty(ZoneInteractionDecoder.DecodeAllFromDat(ReadOnlySpan<byte>.Empty));
            Assert.Empty(ZoneInteractionDecoder.DecodeAllFromDat(new byte[] { 1, 2, 3 }));
        }

        [Fact]
        public void DoorTables_SkipTheLiftTables_AndReadDoorsPastTheFirstTable()
        {
            // Alzadaal-like: the first table holds no door; a later one does. A lift table's shaft doors stay out.
            byte[] dat = Section("zl00", 0x36, RidPayload("z001"))
                .Concat(Section("door", 0x36, RidPayload("_20t")))
                .Concat(Section("e237", 0x36, RidPayload("@6l0", 3856, 798)))
                .ToArray();
            var doors = ZoneInteractionDecoder.DecodeDoorTablesFromDat(dat);
            Assert.Equal(new[] { "z001", "_20t" }, doors.Select(r => r.Id));
        }

        /// <summary>Alzadaal Undersea Ruins' doors block while closed (round 4 E2: their records are not in the first table).</summary>
        [Fact]
        public void Alzadaal_DoorsBlock_FromBothLoaders()
        {
            RetailData.SkipIfMissing();
            var collisionOnly = new ResourceManager(GameDirectory);
            collisionOnly.InitializeFileTable();
            Assert.Contains(collisionOnly.TryLoadZoneCollision(72)!.Doors, d => d.Id == "_20t");
            var full = new ResourceManager(GameDirectory);
            full.InitializeFileTable();
            Assert.True(full.TryLoadZone(72, out var zone, out _));
            Assert.Equal(33, zone!.Collision!.Doors.Count);
            var stone = zone.Collision.Doors.Single(d => d.Id == "_20t");
            Assert.Equal(ZoneDoors.FlatDoorHeight, stone.Size.Y);
            // A body walking through the closed stone door at its floor is stopped at the box.
            var floor = new Vector3(stone.Center.X, stone.Center.Y + ZoneDoors.FlatDoorHeight * 0.5f, stone.Center.Z);
            var depth = new Vector3(stone.DepthAxis.X, 0f, stone.DepthAxis.Y) * 3f;
            var end = ZoneDoors.Resolve(new[] { stone }, floor - depth, floor + depth, Radius, StepUp, BodyHeight);
            Assert.True(Vector3.Distance(end, floor + depth) > 1f, $"walked through to {end}");
        }

        /// <summary>
        /// Round 5 E2: the player ran through Alzadaal's closed gate _20d (turned 180 degrees). Stopped at the face, the body
        /// came back a rounding error inside it and the next step let it out freely. Through the locomotion controller it now
        /// stops at the face from either side.
        /// </summary>
        [Theory]
        [InlineData(90f, -34f, -39.3f)]
        [InlineData(270f, -46f, -40.7f)]
        public void Alzadaal_ClosedGate_StopsTheRunningPlayer(float cameraYaw, float startZ, float stopZ)
        {
            RetailData.SkipIfMissing();
            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();
            var world = new WorldState { CurrentZoneId = 72 };
            world.Collision = rm.TryLoadZoneCollision(72);
            var player = new Gordian.Core.World.LocalPlayerState { ServerId = 0x12345678 };
            var me = new PlayerEntity(player.ServerId, 1) { Name = "T", Position = new Vector3(180f, 0f, startZ), IsSpawned = true };
            world.UpsertEntity(me);
            world.UpsertEntity(new WorldEntity(0x010480BB, 187, EntityType.Door) { TransportId = "_20d", AnimationState = ZoneDoors.StatusClosed, Position = new Vector3(180, -2, -40), IsSpawned = true });
            var input = new Gordian.Engine.Input.InputState();
            var controller = new Gordian.Engine.Input.PlayerLocomotionController(input, Gordian.Engine.Input.InputProfile.CreateCompact(), world, player) { CameraYaw = cameraYaw };
            input.SetKeyDown(Gordian.Engine.Input.GordianKey.W);
            for (int i = 0; i < 60; i++) controller.Update(TimeSpan.FromSeconds(0.05));
            Assert.InRange(me.Position.Z, MathF.Min(stopZ, stopZ + MathF.Sign(startZ - stopZ) * 0.2f), MathF.Max(stopZ, stopZ + MathF.Sign(startZ - stopZ) * 0.2f));
        }

        [Fact]
        public void DoorRoutineDecoder_ReadsRotateAndSlideMoves()
        {
            // Modelled on Metalworks _6l0/open: 01 ; 0B sound ; 0D part 0 -80 degrees ; 0D part 1 +80 degrees (70 frames) ; 0C slide.
            var commands = new List<byte>();
            void Command(byte op, int sizeDwords, int delay, int duration, params uint[] body)
            {
                commands.Add(op);
                commands.Add((byte)sizeDwords);
                commands.Add(0);
                commands.Add(0);
                commands.AddRange(BitConverter.GetBytes((ushort)delay));
                commands.AddRange(BitConverter.GetBytes((ushort)duration));
                foreach (uint word in body) commands.AddRange(BitConverter.GetBytes(word));
            }
            uint F(float f) => BitConverter.SingleToUInt32Bits(f);
            Command(0x01, 2, 0, 0);
            Command(0x0B, 8, 0, 0, 0x31323039, 0, 0, F(10), F(3), 0);
            Command(0x0D, 6, 0, 70, 0, F(-1.396f), 0, 0);
            Command(0x0D, 6, 70, 70, 0, F(1.396f), 0, 1);
            Command(0x0C, 6, 10, 20, 0, F(-3.5f), 0, 2);
            Command(0x00, 1, 0, 0);
            byte[] payload = new byte[0x20 + commands.Count];
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x14), 0x20 + 16);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x1C), 70);
            commands.CopyTo(payload, 0x20);

            var routine = DoorRoutineDecoder.Decode(payload)!;
            Assert.Equal(80, routine.TotalFrames); // the slide ends 10 frames after the authored 70
            Assert.Equal(3, routine.Moves.Count);
            Assert.Equal(new DoorMove(DoorMoveKind.Rotate, 0, 70, new Vector3(0, -1.396f, 0), 0), routine.Moves[0]);
            Assert.Equal(new DoorMove(DoorMoveKind.Rotate, 0, 70, new Vector3(0, 1.396f, 0), 1), routine.Moves[1]);
            Assert.Equal(new DoorMove(DoorMoveKind.Slide, 70, 20, new Vector3(0, -3.5f, 0), 2), routine.Moves[2]);
        }

        private static ZoneDoorRoutines GuildRoutines() => new()
        {
            Open = new DoorRoutine
            {
                TotalFrames = 70,
                Moves = new[]
                {
                    new DoorMove(DoorMoveKind.Rotate, 0, 70, new Vector3(0, -1.4f, 0), 0),
                    new DoorMove(DoorMoveKind.Rotate, 0, 70, new Vector3(0, 1.4f, 0), 1),
                },
            },
            Close = new DoorRoutine
            {
                TotalFrames = 70,
                Moves = new[]
                {
                    new DoorMove(DoorMoveKind.Rotate, 0, 70, Vector3.Zero, 0),
                    new DoorMove(DoorMoveKind.Rotate, 0, 70, Vector3.Zero, 1),
                },
            },
        };

        [Fact]
        public void DoorAnimator_PlaysOpenAndClose_FromWhereTheLeavesAre()
        {
            var animator = new DoorAnimator(new Dictionary<string, ZoneDoorRoutines> { ["_6l0"] = GuildRoutines() });
            animator.SetOpen("_6l0", false, 0.0); // first sight: closed, stays shut
            Assert.Equal(DoorLeafPose.Shut, animator.GetPose("_6l0", 0, 0.5));

            animator.SetOpen("_6l0", true, 1.0);
            Assert.Equal(-0.7f, animator.GetPose("_6l0", 0, 1.0 + (35 / 60.0)).Rotation.Y, 3); // half way
            Assert.Equal(1.4f, animator.GetPose("_6l0", 1, 3.0).Rotation.Y, 3);
            Assert.True(animator.IsMoving("_6l0", 1.5));
            Assert.False(animator.IsMoving("_6l0", 3.0));

            // Closed again half way through the close, then reopened: it opens from the half-closed pose.
            animator.SetOpen("_6l0", false, 4.0);
            animator.SetOpen("_6l0", true, 4.0 + (35 / 60.0));
            Assert.Equal(-0.7f, animator.GetPose("_6l0", 0, 4.0 + (35 / 60.0)).Rotation.Y, 3);
            Assert.Equal(-1.4f, animator.GetPose("_6l0", 0, 10.0).Rotation.Y, 3);
        }

        [Fact]
        public void DoorAnimator_StartsAtIntc_AndTakesIntoWhenFirstSeenOpen()
        {
            var routines = GuildRoutines();
            routines.InitClose = new DoorRoutine { TotalFrames = 2, Moves = new[] { new DoorMove(DoorMoveKind.Slide, 0, 2, new Vector3(0, 0.25f, 0), 0) } };
            routines.InitOpen = new DoorRoutine { TotalFrames = 2, Moves = new[] { new DoorMove(DoorMoveKind.Rotate, 0, 2, new Vector3(0, -1.4f, 0), 0) } };
            var animator = new DoorAnimator(new Dictionary<string, ZoneDoorRoutines> { ["_6l0"] = routines });
            Assert.Equal(new Vector3(0, 0.25f, 0), animator.GetPose("_6l0", 0, 0.0).Slide);

            animator.SetOpen("_6l0", true, 5.0); // already open when sent: no animation
            Assert.False(animator.IsMoving("_6l0", 5.0));
            Assert.Equal(-1.4f, animator.GetPose("_6l0", 0, 5.0).Rotation.Y, 3);
        }

        [Fact]
        public void DoorAnimator_FollowsTheEntity_EventStatusFirst()
        {
            var animator = new DoorAnimator(new Dictionary<string, ZoneDoorRoutines> { ["_6l0"] = GuildRoutines() });
            var world = WorldWithDoor(ZoneDoors.StatusClosed);
            animator.Update(world, 0.0);
            world.TryGetByServerId(0x0100F000, out var door);

            door!.EventStatus = ZoneDoors.StatusOpen; // 0x4C during an event
            animator.Update(world, 1.0);
            Assert.True(animator.IsMoving("_6l0", 1.1));

            door.EventStatus = 0; // the event ended: back to the server's closed status
            animator.Update(world, 3.0);
            Assert.Equal(0.0f, animator.GetPose("_6l0", 0, 10.0).Rotation.Y, 3);
        }

        /// <summary>A door is drawn shut as soon as its entity goes, and takes its open pose at once when sent open again (retail, 2026-12-21, #1504).</summary>
        [Fact]
        public void DoorAnimator_DrawsADoorShut_WhenItsEntityGoes()
        {
            var animator = new DoorAnimator(new Dictionary<string, ZoneDoorRoutines> { ["_6l0"] = GuildRoutines() });
            var world = WorldWithDoor(ZoneDoors.StatusOpen);
            animator.Update(world, 0.0);
            Assert.Equal(-1.4f, animator.GetPose("_6l0", 0, 0.0).Rotation.Y, 3);
            world.TryGetByServerId(0x0100F000, out var door);

            world.RemoveEntity(0x0100F000);
            animator.Update(world, 1.0);
            Assert.Equal(DoorLeafPose.Shut, animator.GetPose("_6l0", 0, 1.0));
            Assert.False(animator.IsMoving("_6l0", 1.0));

            door!.IsSpawned = true;
            world.UpsertEntity(door);
            animator.Update(world, 2.0);
            Assert.False(animator.IsMoving("_6l0", 2.0));
            Assert.Equal(-1.4f, animator.GetPose("_6l0", 0, 2.0).Rotation.Y, 3);
        }

        [Fact]
        public void LeafTransform_TurnsTheLeafAboutItsPlacementOrigin()
        {
            var placement = new ZonePlacement("leaf", new Vector3(10, 0, 5), new Vector3(0, MathF.PI / 2, 0), Vector3.One, 100f, BlockId: "_abc");
            var transform = DoorAnimator.LeafTransform(placement, new DoorLeafPose(new Vector3(0, 0.5f, 0), Vector3.Zero));
            Assert.Equal(placement.Position, Vector3.Transform(placement.Position, transform)); // the hinge stays put
            var tip = Vector3.Transform(new Vector3(1, 0, 0), ZoneDefDecoder.CreateTrsMatrix(placement.Position, placement.Rotation, placement.Scale));
            var moved = Vector3.Transform(tip, transform);
            Assert.Equal(1.0f, Vector3.Distance(moved, placement.Position), 3);
            Assert.NotEqual(tip, moved);
            Assert.Equal(Matrix4x4.Identity, DoorAnimator.LeafTransform(placement, DoorLeafPose.Shut));
        }

        [Fact]
        public void ClosedDoor_StopsTheBodyAtItsFace_AndLetsItSlide()
        {
            var closed = new[] { GuildDoor };
            float floor = 1.96f; // the doorway's floor (internal +Y down)
            var start = new Vector3(-98.0f, floor, -18.39f);

            // Straight through: stopped a radius (plus half the door) short of the doorway's centre plane.
            var end = ZoneDoors.Resolve(closed, start, new Vector3(-94.5f, floor, -18.39f), Radius, StepUp, BodyHeight);
            Assert.InRange(end.X, -96.27f - 0.035f - Radius - 0.01f, -96.27f - 0.035f - Radius + 0.01f);

            // At an angle: the move along the door is kept.
            end = ZoneDoors.Resolve(closed, start, new Vector3(-94.5f, floor, -17.89f), Radius, StepUp, BodyHeight);
            Assert.Equal(-17.89f, end.Z, 3);
            Assert.True(end.X < -96.27f - Radius);

            // Beside the doorway, a body far below (another floor), and a body caught inside are not stopped.
            Assert.Equal(-94.5f, ZoneDoors.Resolve(closed, new Vector3(-98.0f, floor, -21.0f), new Vector3(-94.5f, floor, -21.0f), Radius, StepUp, BodyHeight).X, 3);
            Assert.Equal(-94.5f, ZoneDoors.Resolve(closed, new Vector3(-98.0f, floor + 12.0f, -18.39f), new Vector3(-94.5f, floor + 12.0f, -18.39f), Radius, StepUp, BodyHeight).X, 3);
            Assert.Equal(-95.0f, ZoneDoors.Resolve(closed, new Vector3(-96.27f, floor, -18.39f), new Vector3(-95.0f, floor, -18.39f), Radius, StepUp, BodyHeight).X, 3);
        }

        [Fact]
        public void EvaluateClosed_FollowsTheDoorsStatus()
        {
            Assert.Single(ZoneDoors.EvaluateClosed(WorldWithDoor(ZoneDoors.StatusClosed).Collision, WorldWithDoor(ZoneDoors.StatusClosed)));
            var open = WorldWithDoor(ZoneDoors.StatusOpen);
            Assert.Empty(ZoneDoors.EvaluateClosed(open.Collision, open));
            var eventOpen = WorldWithDoor(ZoneDoors.StatusClosed, ZoneDoors.StatusOpen); // 0x4C opened it for the event
            Assert.Empty(ZoneDoors.EvaluateClosed(eventOpen.Collision, eventOpen));
            var eventClosed = WorldWithDoor(ZoneDoors.StatusOpen, ZoneDoors.StatusClosed);
            Assert.Single(ZoneDoors.EvaluateClosed(eventClosed.Collision, eventClosed));

            // No door entity (not sent yet, or never): closed, as on retail (#1504).
            var empty = new WorldState { Collision = new ZoneCollisionMesh(Array.Empty<CollisionTriangle>()) { Doors = new[] { GuildDoor } } };
            Assert.Single(ZoneDoors.EvaluateClosed(empty.Collision, empty));
        }

        /// <summary>A door keeps its last state when its entity goes, until the next zone change (retail, 2026-12-21, #1504).</summary>
        [Fact]
        public void EvaluateClosed_RemovedDoorKeepsItsLastState_UntilTheWorldIsCleared()
        {
            var world = WorldWithDoor(ZoneDoors.StatusOpen);
            var floors = new List<PlatformHeight>();
            world.RemoveEntity(0x0100F000);
            ZoneDoors.AddClosedFloors(world.Collision!, world, floors);
            Assert.Empty(ZoneDoors.EvaluateClosed(world.Collision, world));
            Assert.Empty(floors);

            // Back and closed, then gone again: closed.
            world.UpsertEntity(new WorldEntity(0x0100F000, 0x100, EntityType.Door) { TransportId = "_6l0", AnimationState = ZoneDoors.StatusClosed, IsSpawned = true });
            Assert.Single(ZoneDoors.EvaluateClosed(world.Collision, world));
            world.RemoveEntity(0x0100F000);
            Assert.Single(ZoneDoors.EvaluateClosed(world.Collision, world));

            var zoned = WorldWithDoor(ZoneDoors.StatusOpen);
            zoned.RemoveEntity(0x0100F000);
            zoned.Clear();
            Assert.Single(ZoneDoors.EvaluateClosed(zoned.Collision, zoned));
        }

        /// <summary>A door the server never sent stops the running player at its face (#1504).</summary>
        [Fact]
        public void UnsentDoor_StopsTheRunningPlayer()
        {
            var world = new WorldState { Collision = new ZoneCollisionMesh(new[]
            {
                new CollisionTriangle(new Vector3(-120, 1.96f, -40), new Vector3(-70, 1.96f, -40), new Vector3(-70, 1.96f, 10), -Vector3.UnitY, false, default, false),
                new CollisionTriangle(new Vector3(-120, 1.96f, -40), new Vector3(-70, 1.96f, 10), new Vector3(-120, 1.96f, 10), -Vector3.UnitY, false, default, false),
            }) { Doors = new[] { GuildDoor } } };
            var me = new PlayerEntity(1, 1) { Position = new Vector3(-98.0f, 1.96f, -18.39f), IsSpawned = true };
            world.UpsertEntity(me);
            var input = new Gordian.Engine.Input.InputState();
            var controller = new Gordian.Engine.Input.PlayerLocomotionController(input, Gordian.Engine.Input.InputProfile.CreateCompact(), world,
                new LocalPlayerState { ServerId = 1 }) { CameraYaw = 0f }; // east, +X
            input.SetKeyDown(Gordian.Engine.Input.GordianKey.W);
            for (int i = 0; i < 60; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60));
            Assert.Equal(-96.27f - 0.035f - Radius, me.Position.X, 0.02f);
        }

        [Fact]
        public void S2C_0x00E_CharNpc_DoorCarriesItsDoorId()
        {
            byte[] payload = new byte[0x34];
            payload[0x2C] = (byte)EntitySubKind.Door;
            Encoding.ASCII.GetBytes("_6l0").CopyTo(payload.AsSpan(0x30));
            var npc = new S2C_0x00E_CharNpc(payload);
            Assert.True(npc.TryGetDoorObjectId(out string id));
            Assert.Equal("_6l0", id);
            Assert.False(npc.TryGetTransport(out _, out _, out _));

            payload[0x2C] = (byte)EntitySubKind.Elevator;
            Assert.False(new S2C_0x00E_CharNpc(payload).TryGetDoorObjectId(out _));
        }

        [Fact]
        public void Doors_AreTargetable_TransportsAreNot()
        {
            // LSB names its doors ("Door:House"); retail targets them like NPCs, the cursor at the door's middle.
            Assert.True(Gordian.Engine.Input.TargetCycling.IsTargetable(new WorldEntity(1, 1, EntityType.Door) { Name = "Door:House", IsSpawned = true }));
            Assert.False(Gordian.Engine.Input.TargetCycling.IsTargetable(new WorldEntity(2, 2, EntityType.Elevator) { Name = "_6l0", IsSpawned = true }));
        }

        [Fact]
        public void OrderDoorParts_PutsTheLeftLeafFirst()
        {
            static DoorLeaf Leaf(int part, string mesh) => new(part, new ZonePlacement(mesh, Vector3.Zero, Vector3.Zero, Vector3.One, 1f, BlockId: "_6le"), new List<MeshGroup>());
            var leaves = new List<DoorLeaf> { Leaf(0, "plgdoor2r"), Leaf(1, "plgdoor2l") };
            ZoneDataLoader.OrderDoorParts(leaves);
            Assert.Equal(("plgdoor2l", 0), (leaves[0].Placement.MeshId, leaves[0].Part));
            Assert.Equal(("plgdoor2r", 1), (leaves[1].Placement.MeshId, leaves[1].Part));

            var same = new List<DoorLeaf> { Leaf(0, "door01"), Leaf(1, "door01") };
            ZoneDataLoader.OrderDoorParts(same);
            Assert.Equal(0, same[0].Part);
        }

        [Fact]
        public void Metalworks_DoorsLoadFromBothLoaders_AndTheirLeavesSwingClear()
        {
            RetailData.SkipIfMissing();

            var collisionOnly = new ResourceManager(GameDirectory);
            collisionOnly.InitializeFileTable();
            var headless = collisionOnly.TryLoadZoneCollision(237)!;
            var full = new ResourceManager(GameDirectory);
            full.InitializeFileTable();
            Assert.True(full.TryLoadZone(237, out var zone, out _));

            // 19 doorways (_6l0-_6li), each with its leaves and its open / close routines.
            Assert.Equal(19, headless.Doors.Count);
            Assert.Equal(19, zone!.Collision!.Doors.Count);
            var guild = zone.Collision.Doors.Single(d => d.Id == "_6l0");
            Assert.Equal(2.01f, guild.Size.X, 2);
            Assert.Equal(2, zone.DoorLeaves["_6l0"].Count);
            Assert.Equal(70, zone.DoorRoutines["_6l0"].Open!.TotalFrames);
            Assert.DoesNotContain(zone.MeshGroups, g => g.Name.StartsWith("guilddoor", StringComparison.OrdinalIgnoreCase));

            // The collision soup has no leaves: a closed doorway is open in it, and blocks only through ZoneDoors.
            var through = new Vector3(-98.0f, 1.96f, -18.39f);
            Assert.False(zone.Collision.TryRaycast(new Vector3(-98.0f, 0.59f, -18.39f), new Vector3(-94.5f, 0.59f, -18.39f), false, out _));
            Assert.True(ZoneDoors.Resolve(new[] { guild }, through, through with { X = -94.5f }, Radius, StepUp, BodyHeight).X < -96.27f);

            // Opened, every leaf leaves the doorway's plane, both leaves of a door to the same side.
            var animator = new DoorAnimator(zone.DoorRoutines);
            foreach (var door in zone.Collision.Doors)
            {
                if (!zone.DoorLeaves.TryGetValue(door.Id, out var leaves) || leaves.Count != 2) continue;
                animator.SetOpen(door.Id, false, 0.0);
                animator.SetOpen(door.Id, true, 0.0);
                var sides = new List<float>();
                foreach (var leaf in leaves)
                {
                    var vertices = leaf.Submeshes.SelectMany(m => m.Vertices).Select(v => new Vector3(-v.Position.X, -v.Position.Y, v.Position.Z)).ToList();
                    var centre = vertices.Aggregate(Vector3.Zero, (a, b) => a + b) / vertices.Count;
                    var opened = Vector3.Transform(centre, DoorAnimator.LeafTransform(leaf.Placement, animator.GetPose(door.Id, leaf.Part, 10.0)));
                    float depth = Vector2.Dot(new Vector2(opened.X - door.Center.X, opened.Z - door.Center.Z), door.DepthAxis);
                    _output.WriteLine($"{door.Id} {leaf.Placement.MeshId}#{leaf.Part}: depth {depth:F2}");
                    Assert.True(MathF.Abs(depth) > 0.3f);
                    sides.Add(MathF.Sign(depth));
                }
                Assert.Equal(sides[0], sides[1]);
            }
        }

        private static ZoneCollisionMesh? LoadZone(int zoneId)
        {
            RetailData.SkipIfMissing();
            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();
            return rm.TryLoadZoneCollision(zoneId);
        }

        /// <summary>
        /// A closed door holds at the top of its box, whatever the box's shape. The heights are where the retail client stands on
        /// local LandSandBoat: trap doors (#1448, 2026-12-19), Oldton Movalpolos' drop floor, a Pso'Xja panel, a lying box with a
        /// floor close under it (Halvung, The Eldieme Necropolis [S]), one turned 45 degrees (Caedarva Mire), a cube (<c>_47j</c>)
        /// and upright doors 2.0 and 0.1 thick (Talacca Cove, Metalworks) (#1463, 2026-12-20).
        /// </summary>
        [Theory]
        [InlineData(151, "_478", -72.753f)]
        [InlineData(151, "_47a", 0.248f)]
        [InlineData(151, "_47d", 24.092f)]
        [InlineData(151, "_47j", -2.2f)]
        [InlineData(11, "_0b3", 11.8f)]
        [InlineData(9, "_i9x", 16.0f)]
        [InlineData(62, "_1qg", 18.4f)]
        [InlineData(175, "_mv7", -34.1f)]
        [InlineData(79, "_275", -0.6f)]
        [InlineData(57, "_1l0", -19.0f)]
        [InlineData(237, "_6l9", -18.7f)]
        public void ClosedDoor_HoldsAtTheTopOfItsBox(int zoneId, string id, float height)
        {
            var zone = LoadZone(zoneId)!;
            var door = zone.Doors.Single(d => d.Id == id);
            var world = new WorldState { Collision = zone };
            var other = new WorldEntity(2, 2, EntityType.Npc) { Position = new Vector3(door.Center.X, height - 0.3f, door.Center.Z), IsSpawned = true };
            Assert.Equal(height, EntityGrounding.GetDisplayHeight(other, zone, MovingPlatforms.Evaluate(zone, world, 0.0)), 0.06f);
        }

        /// <summary>
        /// Oldton Movalpolos' three drop floors (#1463), walked from (168, -60) to (194, -60) as on retail: closed, across at
        /// 11.8 to 12.0; open, down to 20.0.
        /// </summary>
        [Theory]
        [InlineData(ZoneDoors.StatusClosed)]
        [InlineData(ZoneDoors.StatusOpen)]
        public void OldtonDropFloors_AreCrossedOnlyWhileClosed(byte status)
        {
            var world = new WorldState { Collision = LoadZone(11)! };
            var me = new PlayerEntity(1, 1) { Position = new Vector3(168f, 12f, -60f), IsSpawned = true };
            world.UpsertEntity(me);
            ushort index = 0x100;
            foreach (var id in new[] { "_0b3", "_0b4", "_0b5" })
                world.UpsertEntity(new WorldEntity(0x100B000u + index, index++, EntityType.Door) { TransportId = id, AnimationState = status, IsSpawned = true });
            // The barrier around the floors, which LandSandBoat sends open.
            world.UpsertEntity(new WorldEntity(0x100B1D9, 0x1D9, EntityType.Door) { TransportId = "_0ba", AnimationState = ZoneDoors.StatusOpen, IsSpawned = true });
            var input = new Gordian.Engine.Input.InputState();
            var controller = new Gordian.Engine.Input.PlayerLocomotionController(input, Gordian.Engine.Input.InputProfile.CreateCompact(), world,
                new LocalPlayerState { ServerId = 1 }) { CameraYaw = 0f }; // east, +X
            input.SetKeyDown(Gordian.Engine.Input.GordianKey.W);
            float lowest = me.Position.Y;
            for (int i = 0; i < 600 && me.Position.X < 194f; i++)
            {
                controller.Update(TimeSpan.FromSeconds(1.0 / 60));
                lowest = MathF.Max(lowest, me.Position.Y); // +Y is down
            }
            if (status == ZoneDoors.StatusClosed)
            {
                Assert.True(me.Position.X >= 194f, $"{me.Position}");
                Assert.Equal(12f, lowest, 0.05f);
            }
            else
            {
                Assert.Equal(20f, lowest, 0.05f);
            }
        }

        /// <summary>
        /// Zoning in over a closed drop floor stands the player on it (#1463): the arrival used the platforms of the zone the
        /// player came from.
        /// </summary>
        [Fact]
        public void ZoningInOverAClosedDropFloor_StandsOnIt()
        {
            var world = new WorldState { Collision = LoadZone(237)! };
            var me = new PlayerEntity(1, 1) { Position = new Vector3(0f, -16f, 0f), IsSpawned = true };
            world.UpsertEntity(me);
            var player = new LocalPlayerState { ServerId = 1 };
            var controller = new Gordian.Engine.Input.PlayerLocomotionController(new Gordian.Engine.Input.InputState(),
                Gordian.Engine.Input.InputProfile.CreateCompact(), world, player);
            controller.Update(TimeSpan.FromSeconds(1.0 / 60));

            world.Collision = LoadZone(11)!;
            me.Position = new Vector3(175f, 11.5f, -60f);
            controller.SettleOnGround(me);
            Assert.Equal(11.8f, me.Position.Y, 0.02f);
        }

        /// <summary>
        /// A Garlaige Citadel plate (#1463) is two boxes: the raised one opens as a player steps on it, and the player comes down
        /// onto the pressed one (retail, 2026-12-20: -0.506 raised, -0.1625 pressed), not onto the ledge beside it.
        /// </summary>
        [Fact]
        public void GarlaigePlate_LowersThePlayerOntoThePressedPlate()
        {
            var zone = LoadZone(200)!;
            var world = new WorldState { Collision = zone };
            var me = new PlayerEntity(1, 1) { Position = new Vector3(-207.25f, -0.51f, 226.3f), IsSpawned = true };
            world.UpsertEntity(me);
            var raised = new WorldEntity(0x10C8000, 0x100, EntityType.Door) { TransportId = "_5k1", AnimationState = ZoneDoors.StatusClosed, IsSpawned = true };
            world.UpsertEntity(raised);
            var controller = new Gordian.Engine.Input.PlayerLocomotionController(new Gordian.Engine.Input.InputState(),
                Gordian.Engine.Input.InputProfile.CreateCompact(), world, new LocalPlayerState { ServerId = 1 });
            void Run() { for (int i = 0; i < 30; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60)); }

            Run();
            Assert.Equal(-0.51f, me.Position.Y, 0.02f);
            raised.AnimationState = ZoneDoors.StatusOpen;
            Run();
            Assert.Equal(-0.16f, me.Position.Y, 0.02f);
        }

        /// <summary>The floor is turned with its box: retail holds 2.5 from the centre of one at 45 degrees, not beside its corner.</summary>
        [Fact]
        public void DoorFloor_IsTurnedWithItsBox()
        {
            var floor = new DoorBlocker("_275", new Vector3(-264.5f, -0.35f, -28.3f), MathF.PI / 4, new Vector3(4f, 0.5f, 4f)).Floor;
            Assert.Equal(-0.6f, floor.AuthoredHeight, 3);
            Assert.True(floor.Contains(-262f, -28.3f));
            Assert.False(floor.Contains(-262.7f, -26.5f));

            // The width and depth axes of the wall it belongs to.
            var along = new Vector2(GuildDoor.Center.X, GuildDoor.Center.Z) + GuildDoor.WidthAxis;
            var through = new Vector2(GuildDoor.Center.X, GuildDoor.Center.Z) + (GuildDoor.DepthAxis * 0.1f);
            Assert.True(GuildDoor.Floor.Contains(along.X, along.Y));
            Assert.False(GuildDoor.Floor.Contains(through.X, through.Y));
        }

        /// <summary>A door box authored flat blocks as a tall doorway, but its floor is the box itself.</summary>
        [Fact]
        public void FlatDoor_HasItsFloorAtTheBox()
        {
            var door = Assert.Single(ZoneDoors.CreateBlockers(new[] { new ZoneInteraction("_20t", new Vector3(1f, 2f, 3f), 0f, new Vector3(1.73f, 0f, 1.5f)) }));
            Assert.Equal(ZoneDoors.FlatDoorHeight, door.Size.Y);
            Assert.Equal(2f, door.Floor.AuthoredHeight);
        }

        /// <summary>
        /// A door is a floor unless the server says it is open; one it has not sent holds, as on retail. The same array comes back
        /// until a door changes (#724).
        /// </summary>
        [Fact]
        public void Evaluate_ListsTheClosedDoorsFloors()
        {
            var world = new WorldState { Collision = new ZoneCollisionMesh(Array.Empty<CollisionTriangle>()) { Doors = new[] { GuildDoor } } };
            var unsent = MovingPlatforms.Evaluate(world.Collision, world, 0.0);
            Assert.Same(GuildDoor.Floor, Assert.Single(unsent).Platform);

            var door = new WorldEntity(0x0100F000, 0x100, EntityType.Door) { TransportId = "_6l0", AnimationState = ZoneDoors.StatusClosed, IsSpawned = true };
            world.UpsertEntity(door);
            Assert.Same(unsent, MovingPlatforms.Evaluate(world.Collision, world, 1.0));
            var other = WorldWithDoor(ZoneDoors.StatusOpen); // another session on the same mesh, which sees the door open
            Assert.Empty(MovingPlatforms.Evaluate(world.Collision, other, 1.0));
            Assert.Same(unsent, MovingPlatforms.Evaluate(world.Collision, world, 1.0));
            door.AnimationState = ZoneDoors.StatusOpen;
            Assert.Empty(MovingPlatforms.Evaluate(world.Collision, world, 2.0));
            door.EventStatus = ZoneDoors.StatusClosed;
            Assert.Single(MovingPlatforms.Evaluate(world.Collision, world, 3.0));
        }

        /// <summary>
        /// Castle Oztroja's <c>_478</c> (#1448), as retail does it (2026-12-19): it holds a player while it is closed, drops one
        /// standing still when its status turns to 8, and holds again once it has closed.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)] // resting: retail drops a player with /heal on too
        public void TrapDoor_HoldsWhileClosed_AndDropsAStandingPlayerAsItOpens(bool resting)
        {
            var zone = LoadZone(151)!;
            var world = new WorldState { Collision = zone };
            var start = new Vector3(-100f, -72.75f, -20f);
            var me = new PlayerEntity(1, 1) { Position = start, IsSpawned = true };
            world.UpsertEntity(me);
            var player = new LocalPlayerState { ServerId = 1 };
            var input = new Gordian.Engine.Input.InputState();
            var controller = new Gordian.Engine.Input.PlayerLocomotionController(input, Gordian.Engine.Input.InputProfile.CreateCompact(), world, player);
            void Run(int ticks) { for (int i = 0; i < ticks; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60)); }

            // Before the server has sent the door, and while it is closed, also walking about on it.
            Run(5);
            Assert.Equal(-72.75f, me.Position.Y, 0.02f);
            var door = new WorldEntity(0x1097000, 0x100, EntityType.Door) { TransportId = "_478", AnimationState = ZoneDoors.StatusClosed, IsSpawned = true };
            world.UpsertEntity(door);
            input.SetKeyDown(Gordian.Engine.Input.GordianKey.W);
            Run(10);
            input.SetKeyUp(Gordian.Engine.Input.GordianKey.W);
            Run(5);
            Assert.True(Vector3.Distance(start, me.Position) > 0.3f);
            Assert.Equal(-72.75f, me.Position.Y, 0.02f);

            if (resting)
            {
                var status = new byte[0x60];
                status[44] = Gordian.Core.Animation.RestPosture.StatusHealing;
                player.UpdateFromCharStatus(new S2C_0x037_CharStatus(status));
            }
            door.AnimationState = ZoneDoors.StatusOpen;
            Run(120);
            Assert.Equal(-55.75f, me.Position.Y, 0.2f);
            if (resting) return;

            // Closed again: it neither lifts the player below nor keeps it from walking under the door, and holds one on top.
            door.AnimationState = ZoneDoors.StatusClosed;
            me.Position = new Vector3(-100f, -55.75f, -24f);
            controller.CameraYaw = 270f; // north, +Z
            input.SetKeyDown(Gordian.Engine.Input.GordianKey.W);
            Run(60);
            input.SetKeyUp(Gordian.Engine.Input.GordianKey.W);
            Assert.True(me.Position.Z > -22f, $"{me.Position}");
            Assert.Equal(-55.75f, me.Position.Y, 0.3f);
            me.Position = start;
            Run(60);
            Assert.Equal(-72.75f, me.Position.Y, 0.02f);
        }

        /// <summary>
        /// #1503: a trap door that opens under a player near its edge drops them all the way, pushed clear of the shaft's walls,
        /// as on retail (2026-12-20 and 21): Castle Oztroja's <c>_478</c> a yalm in from its side (retail lands at x -98.66),
        /// past a 63-degree face, and Pso'Xja's <c>_i9u</c> 0.2, 0.5 and 0.9 yalm past the 0.5-yalm lip round it (retail lands
        /// at x 247.5). One standing on the lip itself stays.
        /// </summary>
        [Theory]
        [InlineData(151, "_478", -97.92f, -72.75f, -20f, -98.6f, -55.75f)]
        [InlineData(9, "_i9u", 246.7f, 0f, 330f, 247.4f, 16.25f)]
        [InlineData(9, "_i9u", 247.0f, 0f, 330f, 247.4f, 16.25f)]
        [InlineData(9, "_i9u", 247.4f, 0f, 330f, 247.4f, 16.25f)]
        [InlineData(9, "_i9u", 246.3f, 0f, 330f, 246.3f, -0.5f)]
        public void TrapDoor_OpeningNearItsEdge_DropsThePlayerAllTheWay(int zoneId, string id, float x, float height, float z, float endX, float endHeight)
        {
            var world = new WorldState { Collision = LoadZone(zoneId)! };
            var me = new PlayerEntity(1, 1) { Position = new Vector3(x, height, z), IsSpawned = true };
            world.UpsertEntity(me);
            var door = new WorldEntity(0x1097000, 0x100, EntityType.Door) { TransportId = id, AnimationState = ZoneDoors.StatusClosed, IsSpawned = true };
            world.UpsertEntity(door);
            var controller = new Gordian.Engine.Input.PlayerLocomotionController(new Gordian.Engine.Input.InputState(),
                Gordian.Engine.Input.InputProfile.CreateCompact(), world, new LocalPlayerState { ServerId = 1 });
            for (int i = 0; i < 5; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60));
            Assert.Equal(height, me.Position.Y, 0.02f);

            door.AnimationState = ZoneDoors.StatusOpen;
            for (int i = 0; i < 120; i++) controller.Update(TimeSpan.FromSeconds(1.0 / 60));
            Assert.Equal(endHeight, me.Position.Y, 0.05f);
            Assert.Equal(endX, me.Position.X, 0.2f);
            Assert.False(controller.IsFalling);
        }

        /// <summary>Another character on a closed trap door is drawn on it, not on the floor below, and falls with it open.</summary>
        [Fact]
        public void TrapDoor_HoldsOtherCharacters_OnlyWhileClosed()
        {
            var zone = LoadZone(151)!;
            var world = new WorldState { Collision = zone };
            var door = new WorldEntity(0x1097000, 0x100, EntityType.Door) { TransportId = "_478", AnimationState = ZoneDoors.StatusClosed, IsSpawned = true };
            world.UpsertEntity(door);
            var other = new WorldEntity(2, 2, EntityType.Npc) { Position = new Vector3(-100f, -72.75f, -20f), IsSpawned = true };

            Assert.Equal(-72.75f, EntityGrounding.GetDisplayHeight(other, zone, MovingPlatforms.Evaluate(zone, world, 0.0)), 0.02f);
            Assert.Equal(string.Empty, other.RidingPlatformId);
            door.AnimationState = ZoneDoors.StatusOpen;
            Assert.Equal(-55.75f, EntityGrounding.GetDisplayHeight(other, zone, MovingPlatforms.Evaluate(zone, world, 0.0)), 0.05f);
        }
    }
}
