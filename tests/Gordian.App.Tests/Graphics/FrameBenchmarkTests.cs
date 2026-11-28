// tests/Gordian.App.Tests/Graphics/FrameBenchmarkTests.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Gordian.App.Graphics;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>The frame benchmark's warm-up, windows and statistics (#687), fed synthetic frame times.</summary>
    public class FrameBenchmarkTests
    {
        private const double Frame = 1.0 / 60;

        private static long Ticks(double seconds) => (long)Math.Round(seconds * Stopwatch.Frequency);

        /// <summary>Feeds frames at <paramref name="times"/> (seconds) and returns every summary they complete.</summary>
        private static List<FrameBenchmarkSummary> Run(FrameBenchmark bench, IEnumerable<double> times)
        {
            var summaries = new List<FrameBenchmarkSummary>();
            foreach (double t in times)
            {
                if (bench.Record(Ticks(t), 2.0) is { } s) summaries.Add(s);
            }
            return summaries;
        }

        /// <summary>Frames every 1/60 s from <paramref name="from"/> to <paramref name="to"/>, plus one late frame.</summary>
        private static IEnumerable<double> Frames(double from, double to, double? hitchAt = null, double hitchSeconds = 0.05)
        {
            double t = from;
            while (t <= to)
            {
                yield return t;
                t += hitchAt is { } h && t >= h && t < h + Frame ? hitchSeconds : Frame;
            }
        }

        [Fact]
        public void WarmUpFramesAreNotCounted()
        {
            var bench = new FrameBenchmark(1, "test");
            // 1.0 s to 3.9 s: inside the 3 s warm-up, and a 0.5 s hitch there changes nothing.
            Assert.Empty(Run(bench, Frames(1.0, 3.9, hitchAt: 2.0, hitchSeconds: 0.5)));
        }

        [Fact]
        public void SummarisesEachWindowAfterTheWarmUp()
        {
            var bench = new FrameBenchmark(1, "test");
            var summaries = Run(bench, Frames(1.0, 6.05));

            Assert.Equal(2, summaries.Count);
            foreach (var s in summaries)
            {
                Assert.InRange(s.Fps, 59.0, 61.0);
                Assert.InRange(s.P50Ms, 16.6, 16.7);
                Assert.InRange(s.P99Ms, 16.6, 16.7);
                Assert.InRange(s.SlowestPercentFps, 59.0, 61.0);
                Assert.Equal(2.0, s.CpuAverageMs, 3);
            }
        }

        [Fact]
        public void AHitchShowsInTheMaxP99AndSlowestPercent()
        {
            var bench = new FrameBenchmark(1, "test");
            var summaries = Run(bench, Frames(1.0, 5.1, hitchAt: 4.5));

            var s = Assert.Single(summaries);
            Assert.InRange(s.MaxMs, 49.9, 50.1);
            Assert.InRange(s.P99Ms, 49.9, 50.1); // one frame in about 58 is the slowest 1 %
            Assert.InRange(s.SlowestPercentFps, 19.9, 20.1);
            Assert.InRange(s.P50Ms, 16.6, 16.7);
        }
    }
}
