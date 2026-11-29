// src/Gordian.App/Graphics/ViewportRenderMode.cs
using System;

namespace Gordian.App.Graphics
{
    /// <summary>How often a viewport window draws (#301).</summary>
    public enum ViewportRenderMode
    {
        /// <summary>The focused viewport window (or the one focused last while another program has the focus): every frame.</summary>
        Full,

        /// <summary>
        /// Wayland only (#694): the focus target while its window is not the active one. Every frame the compositor asks
        /// for, without VSync: each frame waits for its <c>wl_surface.frame</c> callback instead, so no present waits on a
        /// surface the compositor stopped drawing (the window can be hidden without the focus changing).
        /// </summary>
        Paced,

        /// <summary>Any other viewport window: at <see cref="ViewportRenderSettings.BackgroundFrameRate"/>, without VSync.</summary>
        Background,

        /// <summary>Minimised, hidden or fully covered: no frames; only the per-frame game logic ticks, slowly.</summary>
        Paused,
    }

    /// <summary>Which <see cref="ViewportRenderMode"/> a viewport window draws in (#301).</summary>
    public static class ViewportRenderPolicy
    {
        /// <summary>How often a paused viewport still ticks its game logic (sound, action playback, zone loads).</summary>
        public static readonly TimeSpan PausedTickInterval = TimeSpan.FromMilliseconds(100);

        /// <summary>How often a background window checks whether other windows cover it.</summary>
        public static readonly TimeSpan OcclusionCheckInterval = TimeSpan.FromMilliseconds(500);

        /// <summary>
        /// The mode of a window: paused while minimised or not shown, full for the focus target (the focused viewport
        /// window, or the one focused last while no viewport has the focus), background otherwise. Wayland reports no
        /// minimised state, so there the viewport finds a minimised focus target from its frame callbacks and draws it
        /// at the background rate (#694, <c>VeldridViewportControl.WaylandRenderMode</c>).
        /// </summary>
        public static ViewportRenderMode Resolve(bool minimized, bool shown, bool isFocusTarget) =>
            minimized || !shown ? ViewportRenderMode.Paused
            : isFocusTarget ? ViewportRenderMode.Full
            : ViewportRenderMode.Background;

        /// <summary>
        /// The mode of a viewport on Wayland, given its <paramref name="mode"/> from <see cref="Resolve"/> (#694). A focus
        /// target the compositor is not drawing (<paramref name="shown"/> false: its frame callbacks go unanswered,
        /// minimised or on another desktop) draws in the background. One whose window is not active is paced by its frame
        /// callbacks instead of VSync, since its window can be hidden (show desktop, a desktop switch) without the focus
        /// changing, and a VSync present to a hidden surface waits for callbacks that do not come.
        /// </summary>
        public static ViewportRenderMode OnWayland(ViewportRenderMode mode, bool shown, bool windowActive) =>
            mode != ViewportRenderMode.Full ? mode
            : !shown ? ViewportRenderMode.Background
            : windowActive ? ViewportRenderMode.Full
            : ViewportRenderMode.Paced;

        /// <summary>The time between the starts of two frames at <paramref name="framesPerSecond"/>.</summary>
        public static TimeSpan FrameInterval(int framesPerSecond) =>
            TimeSpan.FromSeconds(1.0 / ViewportRenderSettings.ClampFrameRate(framesPerSecond));
    }
}
