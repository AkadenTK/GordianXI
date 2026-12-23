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
        public void Retail_Davoi_ASoundCommandIsHeardAtTheLift()
        {
            RetailData.SkipIfMissing();

            LiftSound davoi = Assert.Single(ReadZone(149)[("@450", "mv10")]);
            Assert.Equal(8055, davoi.SoundId);
            var lift = new Vector3(24.3f, -8.7f, -146.2f);
            Assert.Equal(lift, davoi.PositionAt(2.0, lift));
        }

        [Fact]
        public void Retail_PalboroughMines_OneCopyOfEachSound_AndTheMachineryStaysBelow()
        {
            RetailData.SkipIfMissing();

            // 8016 / 8017 are each named by a generator and by a command; 8018 is the machinery.
            var palborough = ReadZone(143);
            Assert.Equal(new[] { 8016, 8018 }, palborough[("@3z0", "mv01")].Select(s => s.SoundId).Order());
            Assert.Equal(new[] { 8017, 8018 }, palborough[("@3z0", "mv10")].Select(s => s.SoundId).Order());
            Assert.Equal(Vector3.Zero, palborough[("@3z0", "mv01")].Single(s => s.SoundId == 8018).Velocity);
        }

        [Fact]
        public void Retail_FortGhelsba_TheSoundIsKilledAsTheCarStops()
        {
            RetailData.SkipIfMissing();
            Assert.Equal(400 / 60.0, ReadZone(141)[("@3x0", "mv01")].Single().StopSeconds!.Value, 3);
        }

        [Fact]
        public void Retail_PsoXja_EveryLiftHasAKilledSound()
        {
            RetailData.SkipIfMissing();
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

        /// <summary>A world with lift <c>@6l0</c>, whose elevator is on a leg to floor 1 that arrived at 1000.6.</summary>
        private static (WorldState World, WorldEntity Elevator) LiftWorld()
        {
            var platform = new MovingPlatform("@6l0", new Vector2(-59, -15), new Vector2(-53, -9), -10.0f, -10.0f, 2.0f, FromRecord: true, Floor0: 2.0f, Floor1: -10.0f);
            var world = new WorldState { Collision = new ZoneCollisionMesh(Array.Empty<CollisionTriangle>()) { MovingPlatforms = new[] { platform } } };
            var elevator = new WorldEntity(1, 1, EntityType.Elevator) { TransportId = "@6l0", IsSpawned = true };
            SetOff(elevator, 1000, 1000.6, MovingPlatforms.AnimationDown);
            world.UpsertEntity(elevator);
            return (world, elevator);
        }

        private static void SetOff(WorldEntity elevator, uint stamp, double arrival, byte animation)
        {
            elevator.TransportStartSeconds = stamp;
            elevator.TransportObservedSeconds = arrival;
            elevator.AnimationState = animation;
        }

        private static List<LiftLegTracker.Leg> Update(LiftLegTracker tracker, WorldState world, double now)
        {
            var legs = new List<LiftLegTracker.Leg>();
            tracker.Update(world, now, legs);
            return legs;
        }

        [Fact]
        public void Tracker_ReportsEachNewLegOnce()
        {
            var (world, elevator) = LiftWorld();
            var tracker = new LiftLegTracker();
            Update(tracker, world, 1000.7);

            SetOff(elevator, 1018, 1018.6, MovingPlatforms.AnimationUp);
            LiftLegTracker.Leg leg = Assert.Single(Update(tracker, world, 1018.7));
            Assert.Equal(("@6l0", "mv10"), (leg.LiftId, leg.Routine));
            Assert.Empty(Update(tracker, world, 1018.8));

            SetOff(elevator, 1036, 1036.6, MovingPlatforms.AnimationDown);
            Assert.Equal("mv01", Assert.Single(Update(tracker, world, 1036.7)).Routine);
        }

        [Fact]
        public void Tracker_ALiftFirstSeenStartsNothing()
        {
            var (world, _) = LiftWorld();
            Assert.Empty(Update(new LiftLegTracker(), world, 1000.7)); // even one that has just set off
        }

        [Fact]
        public void Tracker_ClearForgetsTheLifts()
        {
            var (world, elevator) = LiftWorld();
            var tracker = new LiftLegTracker();
            Update(tracker, world, 1000.7);

            tracker.Clear(); // another character's view, which first sees the lift on its next leg
            SetOff(elevator, 1018, 1018.6, MovingPlatforms.AnimationUp);
            Assert.Empty(Update(tracker, world, 1018.7));
        }

        [Fact]
        public void Tracker_ALegFoundLateStartsNothing()
        {
            var (world, elevator) = LiftWorld();
            var tracker = new LiftLegTracker();
            Update(tracker, world, 1000.7);

            SetOff(elevator, 1018, 1018.6, MovingPlatforms.AnimationUp);
            Assert.Empty(Update(tracker, world, 1023.0)); // the window was minimised meanwhile
            Assert.Empty(Update(tracker, world, 1023.1));
        }

        [Fact]
        public void Tracker_ALiftSeenAgainStartsNothing()
        {
            var (world, elevator) = LiftWorld();
            var tracker = new LiftLegTracker();
            Update(tracker, world, 1000.7);

            SetOff(elevator, 1018, 0.0, MovingPlatforms.AnimationUp); // out of view and back: its leg was not seen arriving
            Assert.Empty(Update(tracker, world, 1018.7));
        }
    }
}
