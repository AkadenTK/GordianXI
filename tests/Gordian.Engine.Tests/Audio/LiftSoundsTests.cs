// tests/Gordian.Engine.Tests/Audio/LiftSoundsTests.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Containers;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.World;
using Gordian.Core.World.Collision;
using Gordian.Engine.Audio;
using Gordian.Engine.Tests.Resources;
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
        public void Read_AGeneratorAndItsCommandAreOneSound_AndTheKillFrameIsKept()
        {
            // As Palborough Mines' and Fort Ghelsba's: op 0x02 starts a generator, 0x0B names the same sound, 0x1E kills it.
            DatDirectoryNode tree = Tree("@3z0", "@3z0",
                PresentationDatBuilder.SoundPointer("8016", 8016),
                PresentationDatBuilder.SoundPointer("8054", 8054),
                PresentationDatBuilder.Routine("mv01", 400,
                    MotionRoutineBuilder.Command(0x02, 4, 0, 10, "gs01"),
                    MotionRoutineBuilder.Command(0x0B, 8, 0, 0, "8016"),
                    MotionRoutineBuilder.Command(0x1D, 6, 400, 400),
                    MotionRoutineBuilder.Command(0x1E, 4, 0, 0, "gs01")),
                PresentationDatBuilder.Routine("mv10", 400, MotionRoutineBuilder.Command(0x0B, 8, 0, 0, "8054")),
                PresentationDatBuilder.Routine("mv00", 10, MotionRoutineBuilder.Command(0x0B, 8, 0, 0, "8054")));
            var generator = new ZoneSoundEmitter("gs01", 8016, new Vector3(1, 2, 3), 3, 20, Array.Empty<Vector3>(), null, false, 1,
                "even/@3z0", Velocity: new Vector3(0, -0.1f, 0), LifeFrames: 400);

            var sounds = LiftSoundDecoder.Read(tree, new[] { generator });

            Assert.Equal(2, sounds.Count); // mv00 holds the car: not a move
            LiftSound up = Assert.Single(sounds[("@3z0", "mv01")]);
            Assert.Equal((8016, false, 400, 400), (up.SoundId, up.IsCommand, up.StopFrame, up.LifeFrames));
            Assert.Equal(-4.0f, up.PositionAt(1.0, Vector3.Zero).Y, 3); // 60 frames of 0.1 yalms up
            LiftSound command = Assert.Single(sounds[("@3z0", "mv10")]);
            Assert.True(command.IsCommand);
            Assert.Null(command.StopSeconds);
        }

        [Theory]
        [InlineData("@6l1", 1)] // as Metalworks': the pointer sits in the other lift's directory
        [InlineData("fire", 0)] // any other directory looks in itself and its parents only
        public void SoundGenerator_ALiftsPointerIsAlsoLookedForBesideIt(string directory, int found)
        {
            DatDirectoryNode tree = Tree("@6l0", directory,
                PresentationDatBuilder.Section("g000", DatSectionType.ParticleGenerator,
                    ZoneDataLoaderTests.BuildLinkedGeneratorPayload("8083", 0f, ParticleLinkedDataType.Audio)));
            Assert.Equal(found, ZoneSoundEmitterDecoder.Read(tree).Count);
        }

        /// <summary><c>even</c> with sound pointer 8083 in directory <paramref name="first"/> and the sections in <paramref name="second"/> (or both in one).</summary>
        private static DatDirectoryNode Tree(string first, string second, params byte[][] sections)
        {
            byte[] Directory(string name) => PresentationDatBuilder.Section(name, DatSectionType.Directory, new byte[16]);
            byte[] end = PresentationDatBuilder.Section("end", DatSectionType.End, Array.Empty<byte>());
            var dat = new List<byte[]> { Directory("even"), Directory(first), PresentationDatBuilder.SoundPointer("8083", 8083) };
            if (first != second) dat.AddRange(new[] { end, Directory(second) });
            dat.AddRange(sections);
            dat.AddRange(new[] { end, end });
            return DatDirectoryTree.Build(PresentationDatBuilder.Dat(dat.ToArray()));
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
            double now = 1005.0;

            tracker.Update(world, now, legs); // first seen, already under way
            Assert.Empty(legs);
            tracker.Update(world, now, legs);
            Assert.Empty(legs);

            elevator.TransportStartSeconds = 1018;
            elevator.TransportObservedSeconds = 1018.6;
            now = 1018.7;
            elevator.AnimationState = MovingPlatforms.AnimationUp;
            tracker.Update(world, now, legs);
            Assert.Equal(("@6l0", "mv10"), (Assert.Single(legs).LiftId, legs[0].Routine));
            tracker.Update(world, now, legs);
            Assert.Empty(legs);

            elevator.TransportStartSeconds = 1036;
            elevator.TransportObservedSeconds = 1036.6;
            now = 1036.7;
            elevator.AnimationState = MovingPlatforms.AnimationDown;
            tracker.Update(world, now, legs);
            Assert.Equal("mv01", Assert.Single(legs).Routine);

            // The window was minimised: the leg is well under way at the next update.
            elevator.TransportStartSeconds = 1054;
            elevator.TransportObservedSeconds = 1054.6;
            now = 1059.0;
            tracker.Update(world, now, legs);
            Assert.Empty(legs);

            // Out of view and back: the entity is new, so its leg was not seen arriving.
            elevator.TransportStartSeconds = 1072;
            elevator.TransportObservedSeconds = 0.0;
            now = 1075.0;
            tracker.Update(world, now, legs);
            Assert.Empty(legs);

            tracker.Clear();
            tracker.Update(world, now, legs); // another character's view of it
            Assert.Empty(legs);
        }
    }
}
