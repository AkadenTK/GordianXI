// tests/Gordian.Core.Tests/Network/WeatherPacketTests.cs
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Threading.Tasks;
using Gordian.Core.Config;
using Gordian.Core.Network;
using Gordian.Core.Network.Compression;
using Gordian.Core.Network.Crypto;
using Gordian.Core.Network.Packets;
using Gordian.Core.World;
using Xunit;

namespace Gordian.Core.Tests.Network
{
    public class WeatherPacketTests
    {
        [Fact]
        public void S2C_0x057_Weather_DecodesWirePayload()
        {
            byte[] payload = new byte[8];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 1600000000); // StartTime
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 2);          // WeatherNumber (clod)
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(6, 2), 60);         // WeatherOffsetTime

            var weatherPacket = new S2C_0x057_Weather(payload);

            Assert.True(weatherPacket.IsValid);
            Assert.Equal(1600000000u, weatherPacket.StartTime);
            Assert.Equal(2, weatherPacket.WeatherNumber);
            Assert.Equal(60, weatherPacket.WeatherOffsetTime);
        }

        [Fact]
        public void S2C_0x00A_LoginAck_DecodesWeatherNumberAndGameTime()
        {
            byte[] payload = new byte[128];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x1234);     // PlayerId
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 42);         // TargetIndex
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(44, 2), 4);        // ZoneId (Bibiki Bay) at offset 44
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(56, 4), 780000000u); // GameTime at offset 56
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(100, 2), 0);       // WeatherNumber (fine/clear) at offset 100

            var loginAck = new S2C_0x00A_LoginAck(payload);

            Assert.True(loginAck.IsValid);
            Assert.Equal(0x1234u, loginAck.UniqueNo);
            Assert.Equal(42, loginAck.ActorIndex);
            Assert.Equal(4, loginAck.ZoneId);
            Assert.Equal(780000000u, loginAck.GameTime);
            Assert.Equal(0, loginAck.WeatherNumber);
        }

        [Fact]
        public void LifecyclePacketModule_LoginAck_DispatchesWeatherZeroAndServerGameTime()
        {
            var profile = new SessionProfile();
            var module = new LifecyclePacketModule(profile, (m, h) => Task.CompletedTask);
            int weatherEventsCount = 0;
            ushort receivedWeather = 999;
            module.WeatherReceived += w =>
            {
                weatherEventsCount++;
                receivedWeather = w;
            };

            var dispatcher = new PacketDispatcher();
            uint receivedGameTime = 0;
            module.ServerGameTimeReceived += t => receivedGameTime = t;
            module.Register(dispatcher);

            byte[] subPacket = new byte[132]; // 4-byte header + 128-byte payload
            PacketHeader.Write(subPacket.AsSpan(), 0x00A, (ushort)(subPacket.Length / 4), 0);

            BinaryPrimitives.WriteUInt32LittleEndian(subPacket.AsSpan(4, 4), 0xABCD);
            BinaryPrimitives.WriteUInt16LittleEndian(subPacket.AsSpan(8, 2), 10);
            BinaryPrimitives.WriteUInt16LittleEndian(subPacket.AsSpan(4 + 44, 2), 4); // Zone 4
            uint simulatedServerGameTime = (uint)(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - VanaTime.VanadielEpochUnixSeconds + 3600);
            BinaryPrimitives.WriteUInt32LittleEndian(subPacket.AsSpan(4 + 56, 4), simulatedServerGameTime); // GameTime
            BinaryPrimitives.WriteUInt16LittleEndian(subPacket.AsSpan(4 + 100, 2), 0); // Weather 0 (fine)

            var header = new PacketHeader(0x00A, (ushort)subPacket.Length, 0);
            dispatcher.Dispatch(header, subPacket.AsSpan(4));

            Assert.Equal(1, weatherEventsCount);
            Assert.Equal(0, receivedWeather);
            Assert.Equal(simulatedServerGameTime, receivedGameTime);
        }

        private static void DispatchLoginAck(PacketDispatcher dispatcher, uint gameTime)
        {
            byte[] subPacket = new byte[132]; // 4-byte header + 128-byte payload
            PacketHeader.Write(subPacket.AsSpan(), 0x00A, (ushort)(subPacket.Length / 4), 0);
            BinaryPrimitives.WriteUInt32LittleEndian(subPacket.AsSpan(4, 4), 0xABCD);
            BinaryPrimitives.WriteUInt16LittleEndian(subPacket.AsSpan(8, 2), 10);
            BinaryPrimitives.WriteUInt16LittleEndian(subPacket.AsSpan(4 + 44, 2), 4); // Zone 4
            BinaryPrimitives.WriteUInt32LittleEndian(subPacket.AsSpan(4 + 56, 4), gameTime);
            dispatcher.Dispatch(new PacketHeader(0x00A, (ushort)subPacket.Length, 0), subPacket.AsSpan(4));
        }

        /// <summary>
        /// Two sessions in one process (multi-boxing, #290): each login ack synchronizes only its own session's clock,
        /// so sessions on servers whose clocks differ keep different Vana'diel times.
        /// </summary>
        [Fact]
        public void PacketParser_LoginAck_SynchronizesOnlyItsOwnSessionClock()
        {
            var worldA = new WorldState();
            var worldB = new WorldState();
            var dispatcherA = new PacketDispatcher();
            var dispatcherB = new PacketDispatcher();
            _ = new PacketParser(new SessionProfile(), (m, h) => Task.CompletedTask, dispatcher: dispatcherA, world: worldA);
            _ = new PacketParser(new SessionProfile(), (m, h) => Task.CompletedTask, dispatcher: dispatcherB, world: worldB);

            long localDelta = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - VanaTime.VanadielEpochUnixSeconds;
            DispatchLoginAck(dispatcherA, (uint)(localDelta + 3600)); // server A one Earth hour ahead
            DispatchLoginAck(dispatcherB, (uint)(localDelta - 7200)); // server B two Earth hours behind

            // Allow a second of slack for the clock ticking between building and handling the packet.
            Assert.InRange(worldA.Clock.ServerClockOffsetSeconds, 3599, 3601);
            Assert.InRange(worldB.Clock.ServerClockOffsetSeconds, -7201, -7199);

            var now = DateTime.UtcNow;
            long gap = worldA.Clock.GetVanadielSeconds(now) - worldB.Clock.GetVanadielSeconds(now);
            Assert.Equal((worldA.Clock.ServerClockOffsetSeconds - worldB.Clock.ServerClockOffsetSeconds) * VanaTime.TimeMultiplier, gap);
            Assert.NotEqual(worldA.GetTimeOfDayHours(now), worldB.GetTimeOfDayHours(now));
        }

        [Fact]
        public void PacketParser_LoginAckWithoutGameTime_LeavesClockAlone()
        {
            var world = new WorldState();
            world.Clock.SetServerClockOffset(42);
            var dispatcher = new PacketDispatcher();
            _ = new PacketParser(new SessionProfile(), (m, h) => Task.CompletedTask, dispatcher: dispatcher, world: world);

            DispatchLoginAck(dispatcher, 0);

            Assert.Equal(42, world.Clock.ServerClockOffsetSeconds);
        }

        [Fact]
        public void LifecyclePacketModule_DispatchesWeatherPacket_AndFiresEvent()
        {
            var profile = new SessionProfile();
            var module = new LifecyclePacketModule(profile, (m, h) => Task.CompletedTask);
            ushort receivedWeather = 0;
            module.WeatherReceived += w => receivedWeather = w;

            var dispatcher = new PacketDispatcher();
            module.Register(dispatcher);

            byte[] subPacket = new byte[12]; // 4-byte header + 8-byte payload
            PacketHeader.Write(subPacket.AsSpan(), 0x057, 3, 0);

            BinaryPrimitives.WriteUInt32LittleEndian(subPacket.AsSpan(4, 4), 1600000000);
            BinaryPrimitives.WriteUInt16LittleEndian(subPacket.AsSpan(8, 2), 2); // WeatherNumber = 2 (clod)
            BinaryPrimitives.WriteUInt16LittleEndian(subPacket.AsSpan(10, 2), 30);

            var header = new PacketHeader(0x057, 12, 0);
            dispatcher.Dispatch(header, subPacket.AsSpan(4));

            Assert.Equal(2, receivedWeather);
        }

        [Fact]
        public void PacketParser_WeatherPacketUpdatesWorldState()
        {
            var profile = new SessionProfile();
            var world = new WorldState();

            using var suite = new LegacyBlowfishCryptoSuite();
            byte[] key = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
            suite.InitializeKey(key);

            var parser = new PacketParser(profile, (m, h) => Task.CompletedTask, suite, FfxiCodec.Default, dispatcher: null, world: world);

            ushort firedWeather = 0;
            parser.WeatherReceived += w => firedWeather = w;

            // Construct sub-packet 0x057
            byte[] subPacket = new byte[12];
            PacketHeader.Write(subPacket.AsSpan(), 0x057, 3, 0);

            BinaryPrimitives.WriteUInt32LittleEndian(subPacket.AsSpan(4, 4), 1600000000);
            BinaryPrimitives.WriteUInt16LittleEndian(subPacket.AsSpan(8, 2), 2); // clod
            BinaryPrimitives.WriteUInt16LittleEndian(subPacket.AsSpan(10, 2), 0);

            // Compress sub-packet
            byte[] compressed = new byte[64];
            int compLen = FfxiCodec.Default.Compress(subPacket, compressed);

            // Build full datagram: 28-byte header + compressed payload + 32-byte Blowfish signature
            const int headerSize = 28;
            byte[] datagram = new byte[headerSize + compLen + 32];
            compressed.AsSpan(0, compLen).CopyTo(datagram.AsSpan(headerSize));

            int totalDatagramSize = suite.EncryptAndSign(datagram, headerSize, compLen);

            parser.ProcessIncomingChunk(datagram.AsSpan(0, totalDatagramSize));

            Assert.Equal(2, world.WeatherNumber);
            Assert.Equal("clod", world.WeatherId);
            Assert.Equal(2, firedWeather);
        }

        /// <summary>#1255: <see cref="PacketParser.DatagramDispatched"/> follows every sub-packet of the datagram.</summary>
        [Fact]
        public void PacketParser_DatagramDispatched_FollowsTheDatagramsSubPackets()
        {
            using var suite = new LegacyBlowfishCryptoSuite();
            suite.InitializeKey(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
            var parser = new PacketParser(new SessionProfile(), (m, h) => Task.CompletedTask, suite, FfxiCodec.Default, dispatcher: null, world: new WorldState());
            var seen = new List<string>();
            parser.WeatherReceived += w => seen.Add($"weather {w}");
            parser.DatagramDispatched += () => seen.Add("end");

            byte[] subPackets = new byte[24];
            for (int i = 0; i < 2; i++)
            {
                var sub = subPackets.AsSpan(12 * i, 12);
                PacketHeader.Write(sub, 0x057, 3, 0);
                BinaryPrimitives.WriteUInt32LittleEndian(sub.Slice(4, 4), 1600000000);
                BinaryPrimitives.WriteUInt16LittleEndian(sub.Slice(8, 2), (ushort)(i + 1));
            }
            byte[] compressed = new byte[96];
            int compLen = FfxiCodec.Default.Compress(subPackets, compressed);
            const int headerSize = 28;
            byte[] datagram = new byte[headerSize + compLen + 32];
            compressed.AsSpan(0, compLen).CopyTo(datagram.AsSpan(headerSize));
            int totalDatagramSize = suite.EncryptAndSign(datagram, headerSize, compLen);

            parser.ProcessIncomingChunk(datagram.AsSpan(0, totalDatagramSize));

            Assert.Equal(new[] { "weather 1", "weather 2", "end" }, seen);
        }
    }
}
