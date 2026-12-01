// tests/Gordian.Core.Tests/Network/PositionReportTests.cs
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading.Tasks;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Core.World;
using Xunit;

namespace Gordian.Core.Tests.Network
{
    /// <summary>
    /// #723: C2S 0x015 sends the player's main target as <c>facetarget</c> (not the player's own index) and reflects the
    /// server's TargetMode / RunMode bits from S2C 0x00D. XiPackets world/client/0x0015 and world/server/0x000D.
    /// </summary>
    public sealed class PositionReportTests
    {
        private const uint LocalId = 0x00010001;
        private const uint OtherId = 0x00010002;

        private static void SendPc(PacketDispatcher dispatcher, uint id, EntityUpdateFlags flags, uint flags0)
        {
            byte[] payload = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), id);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 1025);
            payload[6] = (byte)flags;
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20, 4), flags0);
            dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(payload.Length + 4), 1), payload);
        }

        private static (LocalPlayerState Local, PacketDispatcher Dispatcher) Harness()
        {
            var local = new LocalPlayerState { ServerId = LocalId };
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(new WorldState(), local, (c, e) => Task.CompletedTask).Register(dispatcher);
            return (local, dispatcher);
        }

        [Fact]
        public void CharPc_DecodesRunModeAndTargetMode()
        {
            byte[] payload = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20, 4), 1u << 13);
            Assert.True(new S2C_0x00D_CharPc(payload).RunMode);
            Assert.False(new S2C_0x00D_CharPc(payload).TargetMode);

            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20, 4), 1u << 14);
            Assert.False(new S2C_0x00D_CharPc(payload).RunMode);
            Assert.True(new S2C_0x00D_CharPc(payload).TargetMode);
        }

        [Fact]
        public void OwnPositionUpdate_SetsTheModesToReflect_AndALaterOneClearsThem()
        {
            var (local, dispatcher) = Harness();

            SendPc(dispatcher, LocalId, EntityUpdateFlags.Position, (1u << 13) | (1u << 14));
            Assert.True(local.ServerRunMode);
            Assert.True(local.ServerTargetMode);

            SendPc(dispatcher, LocalId, EntityUpdateFlags.Position, 0);
            Assert.False(local.ServerRunMode);
            Assert.False(local.ServerTargetMode);
        }

        [Fact]
        public void AnotherPlayersUpdate_LeavesTheModesAlone()
        {
            var (local, dispatcher) = Harness();

            SendPc(dispatcher, OtherId, EntityUpdateFlags.Position, (1u << 13) | (1u << 14));

            Assert.False(local.ServerRunMode);
            Assert.False(local.ServerTargetMode);
        }

        [Fact]
        public void OwnUpdateWithoutPosition_LeavesTheModesAlone()
        {
            var (local, dispatcher) = Harness();
            SendPc(dispatcher, LocalId, EntityUpdateFlags.Position, 1u << 13);

            // Flags0 is written only with the position; a General-only update carries zeros there.
            SendPc(dispatcher, LocalId, EntityUpdateFlags.General, 0);

            Assert.True(local.ServerRunMode);
        }

        /// <summary>
        /// The heartbeat sends the main target's index, not the player's own (the bug: LandSandBoat's <c>getCursorTarget()</c>
        /// returned the player), and 0 once the target is gone.
        /// </summary>
        [Fact]
        public async Task Heartbeat_SendsTheMainTargetIndex_NotThePlayersOwn()
        {
            var inspected = new List<PacketLogEntry>();
            using var mgr = new SessionNetworkManager("127.0.0.1", 59995);
            mgr.PacketInspected += (s, e) =>
            {
                if (e.Direction != PacketDirection.Outbound || e.PacketId != 0x015) return;
                lock (inspected) inspected.Add(e);
            };
            mgr.LocalActorIndex = 0x400;
            mgr.Parser.LocalPlayer.MainTargetIndex = 113;

            await mgr.ConnectAsync();
            try
            {
                mgr.CurrentState = SessionState.ActiveInWorld;
                Assert.True(await SentAsync(113));

                mgr.Parser.LocalPlayer.MainTargetIndex = 0;
                Assert.True(await SentAsync(0));
            }
            finally
            {
                mgr.Disconnect();
            }

            lock (inspected)
            {
                Assert.DoesNotContain(inspected, e => FaceTargetOf(e) == 0x400);
                Assert.All(inspected, e => Assert.Equal(0, e.RawBytes[21]));
            }

            static int FaceTargetOf(PacketLogEntry e) => BinaryPrimitives.ReadUInt16LittleEndian(e.RawBytes.AsSpan(22, 2));

            async Task<bool> SentAsync(int faceTarget)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (clock.ElapsedMilliseconds < 5000)
                {
                    lock (inspected)
                    {
                        if (inspected.Count > 0 && FaceTargetOf(inspected[^1]) == faceTarget) return true;
                    }
                    await Task.Delay(25);
                }
                return false;
            }
        }
    }
}
