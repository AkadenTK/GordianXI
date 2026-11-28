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
    /// PROTOTYPE (Wayland viewport spike): on Avalonia's Wayland backend <see cref="NativeControlHost"/> never creates a
    /// native child, so the viewport presents to a <see cref="WaylandSubsurface"/> of its window instead. Created when the
    /// control is loaded (the window's surface exists by then), kept over the control's bounds on every layout pass, and
    /// torn down when it unloads.
    /// </summary>
    public partial class VeldridViewportControl
    {
        private WaylandSubsurface? _waylandSurface;
        private bool _waylandLayoutHooked;

        protected override void OnLoaded(RoutedEventArgs e)
        {
            base.OnLoaded(e);
            if (!OperatingSystem.IsLinux() || _waylandSurface != null || _deviceManager.Device != null) return;
            if (TopLevel.GetTopLevel(this) is not { } top || !AvaloniaWaylandHandles.IsWayland(top)) return;

            if (!AvaloniaWaylandHandles.TryGet(top, out IntPtr display, out IntPtr parent, out string error))
            {
                GordianLog.Error(LogCategories.Graphics, $"Wayland viewport: cannot reach the window's wl_surface ({error}).");
                return;
            }
            try
            {
                _waylandSurface = WaylandSubsurface.Create(display, parent);
                UpdateWaylandSubsurface();
                if (!_waylandLayoutHooked)
                {
                    LayoutUpdated += OnWaylandLayoutUpdated;
                    _waylandLayoutHooked = true;
                }
                double scale = top.RenderScaling;
                GordianLog.Info(LogCategories.Graphics,
                    $"Wayland viewport: presenting to a subsurface (scale {scale:0.##}, wp_viewport {(_waylandSurface.HasViewport ? "yes" : "no")}).");
                InitializeViewport(SwapchainSource.CreateWayland(display, _waylandSurface.Surface),
                    (uint)Math.Max(1, (int)(Bounds.Width * scale)), (uint)Math.Max(1, (int)(Bounds.Height * scale)));
            }
            catch (Exception ex)
            {
                GordianLog.Error(LogCategories.Graphics, $"Wayland viewport initialization failed: {ex.Message}");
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
            if (_waylandSurface is not { } surface) return;
            _waylandSurface = null;
            if (_waylandLayoutHooked)
            {
                LayoutUpdated -= OnWaylandLayoutUpdated;
                _waylandLayoutHooked = false;
            }
            _renderLoopCts?.Cancel();
            // As DestroyNativeControlCore: join the worker and free GPU resources off the dispatcher, then the surface.
            _ = Task.Run(() =>
            {
                StopRenderLoop();
                DisposeViewportResources();
            }).ContinueWith(done => Dispatcher.UIThread.Post(() =>
            {
                if (done.IsFaulted)
                {
                    GordianLog.Error(LogCategories.Graphics, $"Wayland viewport cleanup failed; surface retained: {done.Exception}");
                    return;
                }
                if (OperatingSystem.IsLinux()) surface.Dispose();
                ActiveBackendName = "None";
                GpuDeviceName = "None";
            }), TaskScheduler.Default);
        }

        private void OnWaylandLayoutUpdated(object? sender, EventArgs e) => UpdateWaylandSubsurface();

        /// <summary>Keeps the subsurface over the control: its offset in the window and its logical size.</summary>
        private void UpdateWaylandSubsurface()
        {
            if (!OperatingSystem.IsLinux() || _waylandSurface == null || TopLevel.GetTopLevel(this) is not { } top) return;
            Avalonia.Point origin = this.TranslatePoint(default, top) ?? default;
            _waylandSurface.Update((int)Math.Round(origin.X), (int)Math.Round(origin.Y),
                (int)Math.Round(Bounds.Width), (int)Math.Round(Bounds.Height), top.RenderScaling);
        }
    }
}
