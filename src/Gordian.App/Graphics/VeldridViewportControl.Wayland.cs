// src/Gordian.App/Graphics/VeldridViewportControl.Wayland.cs
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gordian.Core.Diagnostics;
using NeoVeldrid;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// The viewport on Avalonia's Wayland backend (#687, opt-in with <c>GORDIAN_WAYLAND=1</c>). There
    /// <see cref="NativeControlHost"/> never creates a native child, so the swapchain presents to a
    /// <see cref="WaylandSubsurface"/> of the control's window (or PiP popup) instead. It is created when the control is
    /// loaded (the window's surface exists by then), kept over the control's bounds on every layout pass, unmapped while
    /// the control is not effectively visible, resized when the window's scale changes, and torn down when the control
    /// unloads. A load during that teardown waits for it, as a native child created while the old one retires does.
    /// </summary>
    public partial class VeldridViewportControl
    {
        private WaylandSubsurface? _waylandSurface;
        private TopLevel? _waylandTopLevel;
        private IntPtr _waylandParent;

        // Set on the UI thread, read by the render loop: an unmapped surface draws nothing, and a VSync present to it
        // waits for frame callbacks the compositor never sends (about 34 ms each on NVIDIA; a driver may wait longer).
        private volatile bool _waylandUnmapped;

        protected override void OnLoaded(RoutedEventArgs e)
        {
            base.OnLoaded(e);
            if (!OperatingSystem.IsLinux() || _waylandSurface != null || _activeNativeControl != null) return;
            if (TopLevel.GetTopLevel(this) is not { } top || !AvaloniaWaylandHandles.IsWayland(top)) return;
            if (_retiring)
            {
                _pendingInitialization = InitializeWaylandViewport;
                return;
            }
            InitializeWaylandViewport();
        }

        private void InitializeWaylandViewport()
        {
            if (!OperatingSystem.IsLinux() || !IsLoaded || TopLevel.GetTopLevel(this) is not { } top) return;
            if (!AvaloniaWaylandHandles.TryGet(top, out IntPtr display, out IntPtr parent, out string error))
            {
                GordianLog.Error(LogCategories.Graphics,
                    $"Wayland viewport: cannot reach the window's wl_surface ({error}); Avalonia.Wayland " +
                    $"{typeof(AvaloniaWaylandPlatformExtensions).Assembly.GetName().Version} may have changed its internals.");
                return;
            }
            try
            {
                _waylandSurface = WaylandSubsurface.Create(display, parent);
                _waylandParent = parent;
                _waylandTopLevel = top;
                UpdateWaylandSubsurface();
                LayoutUpdated += OnWaylandLayoutUpdated;
                top.ScalingChanged += OnWaylandScalingChanged;
                double scale = top.RenderScaling;
                GordianLog.Info(LogCategories.Graphics,
                    $"Wayland viewport: presenting to a subsurface (scale {scale:0.##}, wp_viewport {(_waylandSurface.HasViewport ? "yes" : "no")}).");
                InitializeViewport(SwapchainSource.CreateWayland(display, _waylandSurface.Surface),
                    (uint)Math.Max(1, (int)(Bounds.Width * scale)), (uint)Math.Max(1, (int)(Bounds.Height * scale)), "wayland");
            }
            catch (Exception ex)
            {
                GordianLog.Error(LogCategories.Graphics, $"Wayland viewport initialization failed: {ex.Message}");
                UnhookWayland();
                DisposeViewportResources();
                _waylandSurface?.Dispose();
                _waylandSurface = null;
                ActiveBackendName = "None";
                GpuDeviceName = "None";
            }
        }

        protected override void OnUnloaded(RoutedEventArgs e)
        {
            base.OnUnloaded(e);
            if (_pendingInitialization == InitializeWaylandViewport) _pendingInitialization = null;
            if (_waylandSurface is not { } surface) return;
            _waylandSurface = null;
            UnhookWayland();
            _retiring = true;
            _renderLoopCts?.Cancel();
            // As DestroyNativeControlCore: join the worker and free GPU resources off the dispatcher, then the surface.
            var retirement = Task.Run(() =>
            {
                StopRenderLoop();
                DisposeViewportResources();
            });
            _ = ReportDelayedRetirement(retirement);
            _ = retirement.ContinueWith(done => Dispatcher.UIThread.Post(() =>
            {
                if (done.IsFaulted)
                {
                    GordianLog.Error(LogCategories.Graphics, $"Wayland viewport cleanup failed; surface retained, restart required: {done.Exception}");
                    return; // Never free a surface after an unproven cleanup.
                }
                if (OperatingSystem.IsLinux()) surface.Dispose();
                ActiveBackendName = "None";
                GpuDeviceName = "None";
                _retiring = false;
                var initialize = _pendingInitialization;
                _pendingInitialization = null;
                initialize?.Invoke();
            }), TaskScheduler.Default);
        }

        private void UnhookWayland()
        {
            LayoutUpdated -= OnWaylandLayoutUpdated;
            if (_waylandTopLevel != null) _waylandTopLevel.ScalingChanged -= OnWaylandScalingChanged;
            _waylandTopLevel = null;
            _waylandParent = IntPtr.Zero;
            _waylandUnmapped = false;
        }

        private void OnWaylandLayoutUpdated(object? sender, EventArgs e) => UpdateWaylandSubsurface();

        /// <summary>
        /// A new scale (the window moved to another output, or the output's scale changed) keeps the logical size, so
        /// <see cref="OnSizeChanged"/> does not run: size the swapchain to the new pixel size here, or the frame is
        /// upscaled.
        /// </summary>
        private void OnWaylandScalingChanged(object? sender, EventArgs e)
        {
            if (_waylandSurface == null || _retiring || _deviceManager.Device == null) return;
            GordianLog.Info(LogCategories.Graphics, $"Wayland viewport: scale {_waylandTopLevel?.RenderScaling:0.##}.");
            PublishSurfaceSize(Bounds.Size);
            UpdateWaylandSubsurface();
        }

        /// <summary>
        /// Keeps the sub-surface over the control (its offset in the window and its logical size), and unmapped (the
        /// render loop paused) while the control is not effectively visible: a sub-surface is not clipped or hidden with
        /// the controls under it.
        /// </summary>
        private void UpdateWaylandSubsurface()
        {
            if (!OperatingSystem.IsLinux() || _waylandSurface is not { } surface || _waylandTopLevel is not { } top) return;
            if (!IsEffectivelyVisible)
            {
                if (surface.IsAttached) GordianLog.Debug(LogCategories.Graphics, "Wayland viewport: hidden, subsurface unmapped.");
                surface.Detach();
                _waylandUnmapped = true;
                return;
            }
            if (!surface.IsAttached)
            {
                surface.Attach(_waylandParent);
                GordianLog.Debug(LogCategories.Graphics, "Wayland viewport: shown, subsurface mapped.");
            }
            _waylandUnmapped = false;
            // Surface-local: relative to the visual root (Avalonia's TopLevelHost), which spans the whole wl_surface.
            // Drawn (client-side) decorations, as on GNOME, put the TopLevel inside it, below the title bar and
            // inside the shadow, so a point relative to the TopLevel would land the sub-surface on the title bar.
            Visual root = this.GetVisualAncestors().LastOrDefault() ?? top;
            Avalonia.Point origin = this.TranslatePoint(default, root) ?? default;
            int x = (int)Math.Round(origin.X), y = (int)Math.Round(origin.Y);
            if (surface.Update(x, y, (int)Math.Round(Bounds.Width), (int)Math.Round(Bounds.Height), top.RenderScaling))
            {
                GordianLog.Debug(LogCategories.Graphics, $"Wayland viewport: subsurface at {x},{y}, {Bounds.Width:0}x{Bounds.Height:0}.");
                // The position (like a new sub-surface) is parent state: it applies when Avalonia next commits the
                // window's surface, which it does only when it draws a frame. Ask for one (see Render), or a move with
                // nothing else to redraw never shows: the CSD title bar stayed covered until the next resize.
                InvalidateVisual();
            }
        }

        /// <summary>
        /// On Wayland, fills the area under the sub-surface. Avalonia draws (and commits) a frame only for a visual
        /// whose drawing changed, and this control draws nothing otherwise, so without it the
        /// <see cref="Visual.InvalidateVisual"/> after a move would not reach the compositor. The fill shows only
        /// where the sub-surface lags a resize.
        /// </summary>
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (_waylandSurface != null) context.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
        }
    }
}
