// tests/Gordian.Core.Tests/Resources/LiftRoutineDecoderTests.cs
using System;
using Gordian.Core.Resources.Containers;
using Gordian.Core.Resources.Graphics;
using Xunit;

namespace Gordian.Core.Tests.Resources
{
    /// <summary>The move time of a lift's routines (#1241); the retail lifts' are in MovingPlatformTests.</summary>
    public class LiftRoutineDecoderTests
    {
        private static readonly byte[] Start = MotionRoutineBuilder.Command(0x02, 4, 0, 10, "g000");
        private static readonly byte[] Move = MotionRoutineBuilder.Command(0x1D, 6, 0, 480);

        [Fact]
        public void MoveFrames_IsTheLiftMovesDuration()
        {
            Assert.Equal(480, LiftRoutineDecoder.MoveFrames(MotionRoutineBuilder.Routine(480, Start, Move)));
            Assert.Equal(0, LiftRoutineDecoder.MoveFrames(MotionRoutineBuilder.Routine(480, Start)));
        }

        [Fact]
        public void MoveFrames_StopsAtATruncatedPayload()
        {
            byte[] payload = MotionRoutineBuilder.Routine(480, Start, Move);
            Assert.Equal(0, LiftRoutineDecoder.MoveFrames(payload.AsSpan(0, 0x10)));
            Assert.Equal(0, LiftRoutineDecoder.MoveFrames(payload.AsSpan(0, 0x20 + Start.Length + 4)));
        }

        [Fact]
        public void ReadMoveSeconds_ReadsTheMovesOfLiftDirectoriesOnly()
        {
            byte[] Directory(string name) => PresentationDatBuilder.Section(name, DatSectionType.Directory, new byte[16]);
            byte[] end = PresentationDatBuilder.Section("end", DatSectionType.End, Array.Empty<byte>());
            byte[] dat = PresentationDatBuilder.Dat(
                Directory("even"),
                Directory("@6l0"), PresentationDatBuilder.Routine("mv00", 10, MotionRoutineBuilder.Command(0x1D, 6, 0, 10)),
                PresentationDatBuilder.Routine("mv01", 480, Start, Move), end,
                Directory("_6ls"), PresentationDatBuilder.Routine("mv01", 480, Move), end,
                end);

            var seconds = LiftRoutineDecoder.ReadMoveSeconds(dat);
            Assert.Equal(8.0f, Assert.Single(seconds).Value);
            Assert.True(seconds.ContainsKey("@6l0"));
        }
    }
}
