// tests/Gordian.Engine.Tests/Audio/LiftSoundsTests.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Containers;
using Gordian.Core.World;
using Gordian.Core.World.Collision;
using Gordian.Engine.Audio;
using Xunit;

namespace Gordian.Engine.Tests.Audio
{
    /// <summary>The sounds of the zones' lifts and when they play (#1241).</summary>
    public class LiftSoundsTests
    {
        private static Dictionary<(string LiftId, string Routine), IReadOnlyList<LiftSound>> ReadZone(int zoneId)
        {
            var rm = new ResourceManager(RetailData.GameDirectory!);
            rm.InitializeFileTable();
            DatDirectoryNode tree = DatDirectoryTree.Build(rm.LoadDatBytesByFileId(ZoneDataLoader.GetZoneModelFileId(zoneId))!);
            return LiftSoundDecoder.Read(tree, ZoneSoundEmitterDecoder.Read(tree));
        }

        [Theory]
        [InlineData("@6l0", -12.0f)]
        [InlineData("@6l1", 12.0f)] // no sound pointers of its own: @6l0's
        public void Retail_Metalworks_RumbleTravelsWithTheCar(string lift, float z)
        {
            RetailData.SkipIfMissing();

            var sounds = ReadZone(237);
            LiftSound up = Assert.Single(sounds[(lift, "mv01")]);
            LiftSound down = Assert.Single(sounds[(lift, "mv10")]);
            Assert.Equal((8083, 8082), (up.SoundId, down.SoundId));
            Assert.Null(up.StopSeconds); // the file's own end is the stop

            // The car runs 1.96 <-> -9.98 over 8 s; the sound stays about a yalm over its floor.
            Assert.Equal(1.0f, up.PositionAt(0.0, Vector3.Zero).Y, 1);
            Assert.Equal(-11.0f, up.PositionAt(8.0, Vector3.Zero).Y, 1);
            Assert.InRange(down.PositionAt(0.0, Vector3.Zero).Y, -12.05f, -10.95f);
            Assert.InRange(down.PositionAt(8.0, Vector3.Zero).Y, -0.05f, 1.05f);
            Assert.Equal(z, up.PositionAt(4.0, Vector3.Zero).Z, 1);
        }

        [Fact]
        public void Retail_OtherLifts()
        {
            RetailData.SkipIfMissing();

            // Davoi has sound commands only: heard at the lift.
            LiftSound davoi = Assert.Single(ReadZone(149)[("@450", "mv10")]);
            Assert.Equal(8055, davoi.SoundId);
            var lift = new Vector3(24.3f, -8.7f, -146.2f);
            Assert.Equal(lift, davoi.PositionAt(2.0, lift));

            // Palborough Mines names 8016 as a generator and as a command: one copy. Its machinery (8018) stays below.
            var palborough = ReadZone(143);
            Assert.Equal(new[] { 8016, 8018 }, palborough[("@3z0", "mv01")].Select(s => s.SoundId).Order());
            Assert.Equal(new[] { 8017, 8018 }, palborough[("@3z0", "mv10")].Select(s => s.SoundId).Order());
            Assert.Equal(Vector3.Zero, palborough[("@3z0", "mv01")].Single(s => s.SoundId == 8018).Velocity);

            // Fort Ghelsba's and Pso'Xja's routines kill the sound as the car stops.
            Assert.Equal(400 / 60.0, ReadZone(141)[("@3x0", "mv01")].Single().StopSeconds!.Value, 3);
            var psoxja = ReadZone(9);
            Assert.Equal(22, psoxja.Count);
            Assert.All(psoxja.Values, sounds => Assert.True(sounds.Single().LifeFrames > 0));
            Assert.Equal(12.0, psoxja[("@093", "mv10")].Single().StopSeconds!.Value, 3);
        }

        [Fact]
        public void Tracker_ReportsALegThatStartsInView()
        {
            var platform = new MovingPlatform("@6l0", new Vector2(-59, -15), new Vector2(-53, -9), -10.0f, -10.0f, 2.0f, FromRecord: true, Floor0: 2.0f, Floor1: -10.0f);
            var world = new WorldState { Collision = new ZoneCollisionMesh(Array.Empty<CollisionTriangle>()) { MovingPlatforms = new[] { platform } } };
            var elevator = new WorldEntity(1, 1, EntityType.Elevator)
            {
                TransportId = "@6l0",
                TransportStartSeconds = 1000,
                AnimationState = MovingPlatforms.AnimationDown,
                IsSpawned = true,
            };
            world.UpsertEntity(elevator);
            var tracker = new LiftLegTracker();
            var legs = new List<LiftLegTracker.Leg>();

            tracker.Update(world, legs); // first seen, already under way
            Assert.Empty(legs);
            tracker.Update(world, legs);
            Assert.Empty(legs);

            elevator.TransportStartSeconds = 1018;
            elevator.AnimationState = MovingPlatforms.AnimationUp;
            tracker.Update(world, legs);
            Assert.Equal(("@6l0", "mv10"), (Assert.Single(legs).LiftId, legs[0].Routine));
            tracker.Update(world, legs);
            Assert.Empty(legs);

            elevator.TransportStartSeconds = 1036;
            elevator.AnimationState = MovingPlatforms.AnimationDown;
            tracker.Update(world, legs);
            Assert.Equal("mv01", Assert.Single(legs).Routine);

            tracker.Clear();
            tracker.Update(world, legs); // another character's view of it
            Assert.Empty(legs);
        }
    }
}
