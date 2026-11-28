// tests/Gordian.App.Tests/Graphics/FrameBenchmarkTests.cs
using System;
using System.Diagnostics;
using Gordian.App.Graphics;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>The frame benchmark's warm-up, windows and statistics (#687), fed explicit frame times.</summary>
    public class FrameBenchmarkTests
    {
        private static long Ticks(double seconds) => (long)Math.Round(seconds * Stopwatch.Frequency);

        [Fact]
        public void Record_IgnoresFramesInTheThreeSecondWarmUp()
        {
            var bench = new FrameBenchmark(0.01, "test");
            Assert.Null(bench.Record(Ticks(1.0), 1.0));
            Assert.Null(bench.Record(Ticks(2.0), 1.0));
            Assert.Null(bench.Record(Ticks(3.9), 1.0));
        }

        [Fact]
        public void Record_SummarisesAWindowWithItsHitch()
        {
            var bench = new FrameBenchmark(0.1, "test");
            Assert.Null(bench.Record(Ticks(1.00), 2.0));
            Assert.Null(bench.Record(Ticks(3.99), 2.0));
            Assert.Null(bench.Record(Ticks(4.00), 2.0)); // the window starts: intervals 10, 20, 50, 20, 20 ms
            Assert.Null(bench.Record(Ticks(4.02), 2.0));
            Assert.Null(bench.Record(Ticks(4.07), 9.0));
            Assert.Null(bench.Record(Ticks(4.09), 2.0));

            FrameBenchmarkSummary s = Assert.NotNull(bench.Record(Ticks(4.11), 2.0));

            Assert.Equal(5, s.Frames);
            Assert.Equal(5, s.Sampled);
            Assert.Equal(5 / 0.11, s.Fps, 1);
            Assert.Equal(24.0, s.AverageMs, 1);
            Assert.Equal(20.0, s.P50Ms, 1);
            Assert.Equal(50.0, s.P99Ms, 1);
            Assert.Equal(50.0, s.MaxMs, 1);
            Assert.Equal(3.4, s.CpuAverageMs, 1);
            Assert.Equal(9.0, s.CpuP99Ms, 1);
        }

        [Fact]
        public void Record_CountsEveryFrameBeyondTheSampleCap()
        {
            var bench = new FrameBenchmark(0.1, "test", maxSamples: 2);
            Assert.Null(bench.Record(Ticks(1.00), 1.0));
            Assert.Null(bench.Record(Ticks(4.00), 1.0)); // the window starts
            Assert.Null(bench.Record(Ticks(4.02), 1.0));
            Assert.Null(bench.Record(Ticks(4.04), 1.0));
            Assert.Null(bench.Record(Ticks(4.06), 1.0));

            FrameBenchmarkSummary s = Assert.NotNull(bench.Record(Ticks(4.10), 1.0));

            Assert.Equal(5, s.Frames);
            Assert.Equal(2, s.Sampled);
            Assert.Equal(5 / 0.1, s.Fps, 1);
        }
    }
}
