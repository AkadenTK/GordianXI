// src/Gordian.App/Graphics/FrameBenchmark.cs
using System;
using System.Diagnostics;
using Gordian.Core.Diagnostics;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// A frame benchmark for comparing presentation paths, such as X11 against the Wayland sub-surface (#687). With
    /// <c>GORDIAN_BENCH_SECONDS=N</c> each viewport window (never a PiP thumbnail) skips its first
    /// <see cref="WarmupSeconds"/> seconds, then logs one <c>Bench[path]</c> line per N seconds of drawn frames: FPS, frame
    /// interval percentiles, 1% low and the render thread's CPU time per frame. Off (null) without the variable. Written
    /// on the window's render thread only. See docs/rendering/viewport-and-terrain.md.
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

        private FrameBenchmark(double windowSeconds, string label)
        {
            _windowSeconds = windowSeconds;
            _label = label;
        }

        /// <summary>A benchmark when <c>GORDIAN_BENCH_SECONDS</c> is set to a positive number, else null.</summary>
        public static FrameBenchmark? FromEnvironment(string label) =>
            double.TryParse(Environment.GetEnvironmentVariable("GORDIAN_BENCH_SECONDS"), out double s) && s > 0
                ? new FrameBenchmark(s, label) : null;

        /// <summary>Records a drawn frame that started at <paramref name="frameStart"/> and took <paramref name="cpuMs"/>.</summary>
        public void Record(long frameStart, double cpuMs)
        {
            if (_start == 0) _start = frameStart;
            if (Seconds(frameStart - _start) < WarmupSeconds) { _lastFrame = frameStart; return; }
            if (_windowStart == 0) _windowStart = frameStart;
            if (_lastFrame != 0 && _count < MaxFrames)
            {
                _intervals[_count] = (float)(Seconds(frameStart - _lastFrame) * 1000);
                _cpu[_count] = (float)cpuMs;
                _count++;
            }
            _lastFrame = frameStart;
            if (Seconds(frameStart - _windowStart) >= _windowSeconds) Flush(frameStart);
        }

        private void Flush(long now)
        {
            int n = _count;
            if (n > 1)
            {
                double elapsed = Seconds(now - _windowStart);
                Array.Sort(_intervals, 0, n);
                Array.Sort(_cpu, 0, n);
                double sum = 0;
                for (int i = 0; i < n; i++) sum += _intervals[i];
                double cpuSum = 0;
                for (int i = 0; i < n; i++) cpuSum += _cpu[i];
                // 1% low: the average FPS of the slowest 1% of frames.
                int worst = Math.Max(1, n / 100);
                double worstSum = 0;
                for (int i = n - worst; i < n; i++) worstSum += _intervals[i];
                GordianLog.Info(LogCategories.Graphics,
                    $"Bench[{_label}] {elapsed:0.0}s frames={n} fps={n / elapsed:0.0} " +
                    $"interval ms avg={sum / n:0.00} p50={Pct(_intervals, n, 50):0.00} p95={Pct(_intervals, n, 95):0.00} " +
                    $"p99={Pct(_intervals, n, 99):0.00} max={_intervals[n - 1]:0.00} low1%={1000 * worst / worstSum:0.0}fps " +
                    $"cpu ms avg={cpuSum / n:0.00} p99={Pct(_cpu, n, 99):0.00}");
            }
            _count = 0;
            _windowStart = now;
        }

        private static float Pct(float[] sorted, int n, int pct) => sorted[Math.Min(n - 1, (int)Math.Ceiling(n * pct / 100.0) - 1)];

        private static double Seconds(long ticks) => ticks / (double)Stopwatch.Frequency;
    }
}
