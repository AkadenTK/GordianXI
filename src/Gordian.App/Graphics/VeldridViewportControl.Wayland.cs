// src/Gordian.App/Graphics/VeldridViewportControl.Wayland.cs
using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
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
        /// Keeps the sub-surface over the control (its offset in the window and its logical size), and unmapped while
        /// the control is not effectively visible: a sub-surface is not clipped or hidden with the controls under it.
        /// </summary>
        private void UpdateWaylandSubsurface()
        {
            if (!OperatingSystem.IsLinux() || _waylandSurface is not { } surface || _waylandTopLevel is not { } top) return;
            if (!IsEffectivelyVisible)
            {
                if (surface.IsAttached) GordianLog.Debug(LogCategories.Graphics, "Wayland viewport: hidden, subsurface unmapped.");
                surface.Detach();
                return;
            }
            if (!surface.IsAttached)
            {
                surface.Attach(_waylandParent);
                GordianLog.Debug(LogCategories.Graphics, "Wayland viewport: shown, subsurface mapped.");
            }
            Avalonia.Point origin = this.TranslatePoint(default, top) ?? default;
            surface.Update((int)Math.Round(origin.X), (int)Math.Round(origin.Y),
                (int)Math.Round(Bounds.Width), (int)Math.Round(Bounds.Height), top.RenderScaling);
        }
    }
}
