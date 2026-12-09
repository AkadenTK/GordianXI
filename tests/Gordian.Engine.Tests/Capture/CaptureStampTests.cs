// tests/Gordian.Engine.Tests/Capture/CaptureStampTests.cs
using System;
using Gordian.Engine.Capture;
using Xunit;

namespace Gordian.Engine.Tests.Capture
{
    /// <summary>The stamp's text line, as the cutscene capture spec writes it ("The stamp").</summary>
    public class CaptureStampTests
    {
        private static CaptureStart Start(string routine, string name) =>
            new(0x010E7001, name, CaptureItemKind.Motion, routine, false, 40);

        [Fact]
        public void SpecExample_FormatsAsTheSpecShowsIt()
        {
            string text = CaptureStamp.Format(344, 615, 132, CaptureStampFlags.Gate,
                new[] { Start("tlk0", "Nonterene"), Start("kesu", "Akaden"), Start("idl0", "A"), Start("idl0", "B"), Start("idl0", "C") });
            Assert.Equal("F000344 E0615 c00132 | GATE | tlk0>Nonterene kesu>Akaden idl0>A +2", text);
        }

        [Fact]
        public void OutsideAnEvent_ShowsDashes_AndLeavesEmptySectionsOut() =>
            Assert.Equal("F000007 E---- c----", CaptureStamp.Format(7, null, null, CaptureStampFlags.None, Array.Empty<CaptureStart>()));

        [Fact]
        public void Flags_InTheSpecsOrder() =>
            Assert.Equal("F000900 E0001 c01800 | GATE ADV CHOICE FORCED",
                CaptureStamp.Format(900, 1, 1800, CaptureStampFlags.Forced | CaptureStampFlags.Choice | CaptureStampFlags.Advance | CaptureStampFlags.Gate,
                    Array.Empty<CaptureStart>()));

        [Fact]
        public void LongRuns_WidenTheFrameNumber() =>
            Assert.Equal("F1234567 E3504 c00000 | oro1>Gondebaud",
                CaptureStamp.Format(1234567, 3504, 0, CaptureStampFlags.None, new[] { Start("oro1", "Gondebaud") }));

        [Fact]
        public void UnnamedEntity_ShowsItsServerId() =>
            Assert.Equal("F000001 E0002 c00004 | bind>0x010E7001",
                CaptureStamp.Format(1, 2, 4, CaptureStampFlags.None, new[] { Start("bind", string.Empty) }));
    }
}
