// src/Gordian.App/Graphics/FrameBenchmark.cs
using System;
using System.Diagnostics;
using System.Globalization;
using Gordian.Core.Diagnostics;

namespace Gordian.App.Graphics
{
    /// <summary>One benchmark window's frame pacing (#687). Times are in milliseconds.</summary>
    internal readonly record struct FrameBenchmarkSummary(
        double Seconds, int Frames, double Fps, double AverageMs, double P50Ms, double P95Ms, double P99Ms, double MaxMs,
        double SlowestPercentFps, double CpuAverageMs, double CpuP99Ms);

    /// <summary>
    /// A frame benchmark for comparing presentation paths, such as X11 against the Wayland sub-surface (#687). With
    /// <c>GORDIAN_BENCH_SECONDS=N</c> each viewport window (never a PiP thumbnail) skips its first
    /// <see cref="WarmupSeconds"/> seconds, then logs one <c>Bench[path]</c> line per N seconds of drawn frames: FPS, frame
    /// interval percentiles, the slowest 1 % of frames as an average rate (<c>slow1%</c>; the performance overlay's "1%
    /// low" is the rate at the 99th percentile interval, which the line shows as <c>p99</c>) and the render thread's CPU
    /// time per frame. Off (null) without the variable. Written on the window's render thread only. See
    /// docs/rendering/viewport-and-terrain.md.
    /// </summary>
    internal sealed class FrameBenchmark
    {
        private const double WarmupSeconds = 3;
        private const int MaxFrames = 1 << 16;

        private readonly double _windowSeconds;
        private readonly string _label;
        private readonly float[] _intervals = new float[MaxFrames];
        private readonly float[] _cpu = new float[MaxFrames];
        private long _start, _windowStart, _lastFrame;
        private int _count;

        /// <summary>A benchmark that summarises every <paramref name="windowSeconds"/> seconds, labelled <paramref name="label"/>.</summary>
        internal FrameBenchmark(double windowSeconds, string label)
        {
            _windowSeconds = windowSeconds;
            _label = label;
        }

        /// <summary>A benchmark when <c>GORDIAN_BENCH_SECONDS</c> is set to a positive number, else null.</summary>
        public static FrameBenchmark? FromEnvironment(string label) =>
            double.TryParse(Environment.GetEnvironmentVariable("GORDIAN_BENCH_SECONDS"), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double s) && s > 0
                ? new FrameBenchmark(s, label) : null;

        /// <summary>
        /// Records a drawn frame that started at <paramref name="frameStart"/> (<see cref="Stopwatch"/> ticks) and took
        /// <paramref name="cpuMs"/>. Returns the window's summary, also logged, when this frame completes a window.
        /// </summary>
        public FrameBenchmarkSummary? Record(long frameStart, double cpuMs)
        {
            if (_start == 0) _start = frameStart;
            if (Seconds(frameStart - _start) < WarmupSeconds) { _lastFrame = frameStart; return null; }
            if (_windowStart == 0) _windowStart = frameStart;
            if (_lastFrame != 0 && _count < MaxFrames)
            {
                _intervals[_count] = (float)(Seconds(frameStart - _lastFrame) * 1000);
                _cpu[_count] = (float)cpuMs;
                _count++;
            }
            _lastFrame = frameStart;
            return Seconds(frameStart - _windowStart) >= _windowSeconds ? Flush(frameStart) : null;
        }

        private FrameBenchmarkSummary? Flush(long now)
        {
            int n = _count;
            FrameBenchmarkSummary? summary = null;
            if (n > 1)
            {
                double elapsed = Seconds(now - _windowStart);
                Array.Sort(_intervals, 0, n);
                Array.Sort(_cpu, 0, n);
                double sum = 0;
                for (int i = 0; i < n; i++) sum += _intervals[i];
                double cpuSum = 0;
                for (int i = 0; i < n; i++) cpuSum += _cpu[i];
                // The slowest 1 % of frames, as their average rate.
                int worst = Math.Max(1, n / 100);
                double worstSum = 0;
                for (int i = n - worst; i < n; i++) worstSum += _intervals[i];
                var s = new FrameBenchmarkSummary(elapsed, n, n / elapsed, sum / n, Pct(_intervals, n, 50),
                    Pct(_intervals, n, 95), Pct(_intervals, n, 99), _intervals[n - 1], 1000 * worst / worstSum,
                    cpuSum / n, Pct(_cpu, n, 99));
                GordianLog.Info(LogCategories.Graphics,
                    $"Bench[{_label}] {s.Seconds:0.0}s frames={s.Frames} fps={s.Fps:0.0} " +
                    $"interval ms avg={s.AverageMs:0.00} p50={s.P50Ms:0.00} p95={s.P95Ms:0.00} " +
                    $"p99={s.P99Ms:0.00} max={s.MaxMs:0.00} slow1%={s.SlowestPercentFps:0.0}fps " +
                    $"cpu ms avg={s.CpuAverageMs:0.00} p99={s.CpuP99Ms:0.00}");
                summary = s;
            }
            _count = 0;
            _windowStart = now;
            return summary;
        }

        private static float Pct(float[] sorted, int n, int pct) => sorted[Math.Min(n - 1, (int)Math.Ceiling(n * pct / 100.0) - 1)];

        private static double Seconds(long ticks) => ticks / (double)Stopwatch.Frequency;
    }
}
