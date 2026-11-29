// src/Gordian.App/Graphics/WaylandFrameCallbacks.cs
using System;
using System.Diagnostics;
using System.Runtime.Versioning;
using NWayland;
using NWayland.Protocols.Wayland;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// Asks the compositor for <c>wl_surface.frame</c> callbacks on the viewport's <see cref="WaylandSubsurface"/>, so the
    /// render loop can tell when the compositor stops drawing it (minimised, on another desktop) without asking Avalonia,
    /// which on Wayland cannot say (#694; <see cref="FrameCallbackTracker"/> holds the rule). One callback is outstanding
    /// at a time. It is requested just before a present, so the Vulkan driver's commit for that frame carries it, and it is
    /// answered on its own event queue, which only the render thread dispatches: Avalonia's Wayland thread reads the
    /// socket, and libwayland files each event on its proxy's queue. Created and disposed on the UI thread while no render
    /// loop runs on the surface; everything else runs on the render thread.
    /// Protocol (wl_surface.frame, wl_callback.done) referenced from the Wayland protocol specification
    /// (https://wayland.freedesktop.org/docs/html/apa.html), through NWayland's bindings (MIT,
    /// https://github.com/kekekeks/NWayland).
    /// </summary>
    [SupportedOSPlatform("linux")]
    internal sealed class WaylandFrameCallbacks : IDisposable
    {
        private readonly WlSurface _surface;
        private readonly WlEventQueue _queue;
        private readonly WlCallback.Listener _listener;
        private readonly FrameCallbackTracker _tracker = new();
        private WlCallback? _callback;

        public WaylandFrameCallbacks(WlDisplay display, WlSurface surface)
        {
            ArgumentNullException.ThrowIfNull(display);
            _surface = surface ?? throw new ArgumentNullException(nameof(surface));
            _queue = display.CreateEventQueue();
            _listener = new WlCallback.Listener.Relay { OnDone = OnDone };
        }

        /// <summary>
        /// Asks for a frame callback when none is outstanding. Call just before presenting, so the present's commit
        /// carries the request.
        /// </summary>
        public void BeforePresent()
        {
            _queue.DispatchPending();
            if (!_tracker.NeedsRequest) return;
            _callback = _surface.Frame(_listener, _queue);
            _tracker.Requested(Stopwatch.GetTimestamp());
        }

        /// <summary>Whether the compositor is drawing the surface, going by the callbacks answered so far.</summary>
        public bool IsShown()
        {
            _queue.DispatchPending();
            return _tracker.IsShown(Stopwatch.GetTimestamp());
        }

        /// <summary>
        /// Whether the surface is in doubt since its window lost the focus (<see cref="FrameCallbackTracker.Doubt"/>):
        /// no callback asked for since has been answered in time.
        /// </summary>
        public bool IsDoubted => _tracker.IsDoubted;

        /// <summary>The window lost the focus, which a minimise does first: doubt the surface until a callback proves it shown.</summary>
        public void Doubt() => _tracker.Doubt();

        /// <summary>
        /// Forgets the outstanding callback (its answer, should one come, is dropped) and counts the surface as shown. For
        /// a render loop that stops presenting while paused.
        /// </summary>
        public void Reset()
        {
            DropCallback();
            _tracker.Reset();
        }

        private void OnDone(WlCallback sender, uint callbackData)
        {
            // The compositor destroys a wl_callback once it is done; drop the client's proxy for it.
            bool current = ReferenceEquals(sender, _callback);
            sender.Dispose();
            if (!current) return;
            _callback = null;
            _tracker.Answered();
        }

        private void DropCallback()
        {
            _callback?.Dispose();
            _callback = null;
        }

        /// <summary>
        /// Drops the outstanding callback, then the queue: a disposed queue hands its remaining proxies to the display's
        /// default queue, where an answer would reach this listener on Avalonia's thread.
        /// </summary>
        public void Dispose()
        {
            DropCallback();
            _queue.Dispose();
        }
    }
}
