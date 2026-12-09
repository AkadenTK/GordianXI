// src/Gordian.Engine/Timing/FrameSlotSchedule.cs
using System;
using System.Diagnostics;
using System.Threading;

namespace Gordian.Engine.Timing
{
    /// <summary>
    /// Retail's 30 updates a second (cutscene capture spec, "Frame rate": 33.3 ms frames targeted): slots 1/30 s apart on a
    /// fixed schedule, so updates average exactly 30 a second. An update that misses a whole slot starts the schedule again
    /// from now, and the time it lost is not made up. The game loop (normal play) and the capture's frames both wait on one.
    /// </summary>
    public sealed class FrameSlotSchedule
    {
        /// <summary>Slots a second.</summary>
        public const int SlotsPerSecond = 30;

        private long _scheduleStart;
        private long _slots;

        /// <summary>
        /// Waits (on the calling thread) until the next slot, sleeping most of the wait and spinning the last millisecond,
        /// and takes it. Returns early when <paramref name="token"/> is cancelled.
        /// </summary>
        public void Wait(CancellationToken token)
        {
            long now = Stopwatch.GetTimestamp();
            long slot = NextSlot(now, ref _scheduleStart, ref _slots, Stopwatch.Frequency);
            long remaining = slot - now;
            if (remaining > Stopwatch.Frequency / 500)
            {
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds((remaining - Stopwatch.Frequency / 1000) / (double)Stopwatch.Frequency));
            }
            while (Stopwatch.GetTimestamp() < slot && !token.IsCancellationRequested) Thread.SpinWait(64);
            _slots++;
        }

        /// <summary>
        /// The time of the next slot (ticks at <paramref name="frequency"/> a second): slot <paramref name="slots"/> of the
        /// schedule from <paramref name="scheduleStart"/>, 1/30 s apart, or <paramref name="now"/> when there is no schedule
        /// yet or the update missed its slot by more than a whole one, which starts the schedule again.
        /// </summary>
        public static long NextSlot(long now, ref long scheduleStart, ref long slots, long frequency)
        {
            long slot = scheduleStart + slots * frequency / SlotsPerSecond;
            if (scheduleStart != 0 && now - slot <= frequency / SlotsPerSecond) return slot;
            scheduleStart = now;
            slots = 0;
            return now;
        }
    }
}
