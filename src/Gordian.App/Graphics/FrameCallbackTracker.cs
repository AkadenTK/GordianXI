// src/Gordian.App/Graphics/FrameCallbackTracker.cs
using System;
using System.Diagnostics;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// Tells from a surface's <c>wl_surface.frame</c> callbacks whether the compositor is showing it (#694). Wayland
    /// reports no minimised state, but a compositor sends no frame callbacks to a surface it does not draw (minimised, on
    /// another desktop), so a callback seen unanswered for longer than <see cref="Timeout"/> means the surface is not
    /// shown. Such a callback stays late when its answer comes (the window was restored, or the compositor answers hidden
    /// surfaces slowly): the surface is shown again only once a callback is answered without having been seen overdue.
    /// Lateness is judged only by <see cref="IsShown"/>, which the caller runs after dispatching the answers that have
    /// arrived, so an answer that came in time while the render thread was busy (a zone load) still counts as in time.
    /// The window losing the focus comes before a minimise, so <see cref="Doubt"/> marks the surface as maybe hidden
    /// until a callback requested after it is answered in time: the caller drops VSync meanwhile, and no VSync present
    /// goes to a surface that was just minimised.
    /// Timestamps are <see cref="Stopwatch.GetTimestamp"/> ticks. Used on the render thread only;
    /// <see cref="WaylandFrameCallbacks"/> feeds it.
    /// </summary>
    internal sealed class FrameCallbackTracker
    {
        /// <summary>
        /// How long a callback may go unanswered before the surface counts as not shown. A shown surface's callback comes
        /// with the compositor's next repaint (17 ms at 60 Hz, 33 ms at 30 Hz); the margin keeps a compositor stall from
        /// dropping the full rate, and with it VSync, which rebuilds the swapchain. Guessed (#694), not calibrated.
        /// </summary>
        public static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(250);

        private static readonly long TimeoutTicks = (long)(Timeout.TotalSeconds * Stopwatch.Frequency);

        private bool _pending;
        private long _requests;
        private long _doubtedThrough = -1;
        private long _requestedAt;
        private bool _seenOverdue;
        private bool _answeredInTime = true;

        /// <summary>Whether no callback is outstanding, so the next present should carry a new request.</summary>
        public bool NeedsRequest => !_pending;

        /// <summary>A callback was requested at <paramref name="now"/>; the next commit carries it.</summary>
        public void Requested(long now)
        {
            _requests++;
            _pending = true;
            _requestedAt = now;
            _seenOverdue = false;
        }

        /// <summary>The outstanding callback was answered: in time unless <see cref="IsShown"/> had seen it overdue.</summary>
        public void Answered()
        {
            if (!_pending) return;
            _pending = false;
            _answeredInTime = !_seenOverdue;
            if (_answeredInTime && _requests > _doubtedThrough) _doubtedThrough = -1;
        }

        /// <summary>
        /// Whether the surface is in doubt: <see cref="Doubt"/> was called and no callback requested since has been
        /// answered in time.
        /// </summary>
        public bool IsDoubted => _doubtedThrough >= 0;

        /// <summary>
        /// Puts the surface in doubt (its window lost the focus, which a minimise does first) until a callback requested
        /// after this call is answered in time.
        /// </summary>
        public void Doubt() => _doubtedThrough = _requests;

        /// <summary>
        /// Whether the surface counts as shown at <paramref name="now"/>: the last callback was answered in time and the
        /// outstanding one, if any, is not overdue. An overdue one is remembered, so its answer counts as late. True
        /// before the first request.
        /// </summary>
        public bool IsShown(long now)
        {
            if (_pending && now - _requestedAt > TimeoutTicks) _seenOverdue = true;
            return _answeredInTime && !(_pending && _seenOverdue);
        }

        /// <summary>
        /// Forgets the outstanding callback and counts the surface as shown, for a render loop that stopped presenting a
        /// while (paused): a request no commit carried says nothing about the compositor.
        /// </summary>
        public void Reset()
        {
            _pending = false;
            _seenOverdue = false;
            _answeredInTime = true;
        }
    }
}
