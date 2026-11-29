// src/Gordian.App/Graphics/ViewportRenderMode.cs
using System;

namespace Gordian.App.Graphics
{
    /// <summary>How often a viewport window draws (#301).</summary>
    public enum ViewportRenderMode
    {
        /// <summary>
        /// The focused viewport window (or the one focused last while another program has the focus; on Wayland only while
        /// its window is active, see <see cref="Paced"/>): every frame. On Wayland with VSync on, the render loop draws it
        /// <see cref="Paced"/> (<see cref="ViewportRenderPolicy.OnWayland"/>, #702).
        /// </summary>
        Full,

        /// <summary>
        /// Wayland only: the focus target while its window is not the active one (#694), and while it is with VSync on
        /// (#702). Every frame the compositor asks for, on a swapchain without VSync: each frame waits for its
        /// <c>wl_surface.frame</c> callback instead, so no present waits on a surface the compositor stopped drawing (the
        /// window can be hidden without the focus changing).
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
        /// window, or the one focused last while no viewport has the focus), background otherwise. On Wayland
        /// (<paramref name="onWayland"/>) an inactive focus target is <see cref="ViewportRenderMode.Paced"/> instead of
        /// full (#694): its window can be hidden (show desktop, a desktop switch) without the focus changing, and a frame
        /// that waits for its callback does not draw for a hidden window at the full rate. Wayland reports no minimised
        /// state either; the viewport finds a hidden focus target from its frame callbacks (<see cref="OnWayland"/>).
        /// </summary>
        public static ViewportRenderMode Resolve(bool minimized, bool shown, bool isFocusTarget, bool isActive, bool onWayland) =>
            minimized || !shown ? ViewportRenderMode.Paused
            : !isFocusTarget ? ViewportRenderMode.Background
            : isActive || !onWayland ? ViewportRenderMode.Full
            : ViewportRenderMode.Paced;

        /// <summary>
        /// The mode a Wayland viewport draws in, given its window's <paramref name="mode"/>. A focus target the compositor
        /// is not drawing (<paramref name="shown"/> false: its frame callbacks go unanswered, minimised or on another
        /// desktop) draws in the background, without VSync, and keeps presenting so its return is seen (#694). With
        /// <paramref name="vsync"/> on, a full-rate window is <see cref="ViewportRenderMode.Paced"/> (#702): the
        /// swapchain on Wayland never waits on the vertical blank, since under Mutter with NVIDIA a FIFO swapchain on the
        /// sub-surface stalls the device and, once rebuilt from the no-VSync one, never gives back an image. Each frame
        /// waits for its frame callback instead, which holds it to the compositor's rate. Wayland frames do not tear
        /// either way, so that is what VSync does there.
        /// </summary>
        public static ViewportRenderMode OnWayland(ViewportRenderMode mode, bool shown, bool vsync) =>
            mode is ViewportRenderMode.Full or ViewportRenderMode.Paced && !shown ? ViewportRenderMode.Background
            : mode == ViewportRenderMode.Full && vsync ? ViewportRenderMode.Paced
            : mode;

        /// <summary>
        /// Whether the swapchain presents on the vertical blank (FIFO): only for a full-rate window with VSync on, and
        /// never on Wayland (<paramref name="onWayland"/>, #702), where <see cref="OnWayland"/> paces those frames by frame
        /// callbacks instead. Background and paced windows never wait for it, so they do not hold the shared device's
        /// lock through a blank.
        /// </summary>
        public static bool PresentsOnVerticalBlank(ViewportRenderMode mode, bool vsync, bool onWayland) =>
            mode == ViewportRenderMode.Full && vsync && !onWayland;

        /// <summary>
        /// Whether a <see cref="ViewportRenderMode.Paced"/> frame keeps waiting for its frame callback (#694): while the
        /// callback is unanswered, for at most one frame interval at <paramref name="backgroundFrameRate"/>, so a hidden
        /// window still presents at the background rate.
        /// </summary>
        public static bool KeepsWaitingForCallback(bool awaitsAnswer, TimeSpan elapsed, int backgroundFrameRate) =>
            awaitsAnswer && elapsed < FrameInterval(backgroundFrameRate);

        /// <summary>The time between the starts of two frames at <paramref name="framesPerSecond"/>.</summary>
        public static TimeSpan FrameInterval(int framesPerSecond) =>
            TimeSpan.FromSeconds(1.0 / ViewportRenderSettings.ClampFrameRate(framesPerSecond));
    }
}
