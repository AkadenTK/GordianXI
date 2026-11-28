// src/Gordian.App/Graphics/WaylandSubsurface.cs
using System;
using System.Runtime.Versioning;
using static Gordian.App.Graphics.WaylandInterop;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// The <c>wl_surface</c> the 3D viewport's Vulkan swapchain presents to on Avalonia's Wayland backend (#687), shown as a
    /// <c>wl_subsurface</c> of the Avalonia window's (or popup's) <c>wl_surface</c>. It stands in for the X11 child window,
    /// which Avalonia's Wayland backend cannot host. It has an empty input region, so the pointer and keyboard stay with the
    /// Avalonia window, and runs desynchronised, so Vulkan commits frames without waiting for Avalonia's.
    /// <c>wp_viewport</c> maps the pixel-sized swapchain onto the logical area, which keeps fractional scales right.
    /// <para>
    /// The surface lives as long as the swapchain; the sub-surface role does not. <see cref="Attach"/> gives the surface its
    /// role on a parent and <see cref="Detach"/> removes it, which unmaps the surface at once (the hidden-control case) while
    /// the swapchain keeps presenting to it. Every object lives on a private <see cref="WaylandQueue"/>, never on Avalonia's
    /// queue, and every request is made on the UI thread.
    /// </para>
    /// Protocol (wl_compositor, wl_subcompositor, wl_surface, wl_region, wl_subsurface, wp_viewporter) referenced from the
    /// Wayland protocol specification (https://wayland.freedesktop.org/docs/html/apa.html) and wayland-protocols
    /// viewporter.xml (https://gitlab.freedesktop.org/wayland/wayland-protocols).
    /// </summary>
    [SupportedOSPlatform("linux")]
    internal sealed unsafe class WaylandSubsurface : IDisposable
    {
        // Request opcodes, in protocol declaration order.
        private const uint CompositorCreateSurface = 0;
        private const uint CompositorCreateRegion = 1;
        private const uint SubcompositorDestroy = 0;
        private const uint SubcompositorGetSubsurface = 1;
        private const uint SurfaceDestroy = 0;
        private const uint SurfaceSetInputRegion = 5;
        private const uint SurfaceCommit = 6;
        private const uint RegionDestroy = 0;
        private const uint SubsurfaceDestroy = 0;
        private const uint SubsurfaceSetPosition = 1;
        private const uint SubsurfaceSetDesync = 5;
        private const uint ViewporterDestroy = 0;
        private const uint ViewporterGetViewport = 1;
        private const uint ViewportDestroy = 0;
        private const uint ViewportSetDestination = 2;

        private static readonly IntPtr CompositorInterface = Export("wl_compositor_interface");
        private static readonly IntPtr SubcompositorInterface = Export("wl_subcompositor_interface");
        private static readonly IntPtr SurfaceInterface = Export("wl_surface_interface");
        private static readonly IntPtr RegionInterface = Export("wl_region_interface");
        private static readonly IntPtr SubsurfaceInterface = Export("wl_subsurface_interface");

        // wp_viewporter is not in libwayland-client: its two interfaces are described here, once per process.
        private static readonly IntPtr ViewporterInterface = NewInterface("wp_viewporter", 1);
        private static readonly IntPtr ViewportInterface = DescribeViewportInterfaces();

        private readonly WaylandQueue _queue;
        private readonly IntPtr _parent;
        private IntPtr _compositor;
        private IntPtr _subcompositor;
        private IntPtr _viewporter;
        private IntPtr _viewport;
        private IntPtr _subsurface;
        private int _lastX = int.MinValue, _lastY = int.MinValue, _lastW, _lastH;

        /// <summary>The <c>wl_surface*</c> to hand to <c>SwapchainSource.CreateWayland</c>.</summary>
        public IntPtr Surface { get; private set; }

        /// <summary>Whether the surface is a sub-surface of a parent now (shown), rather than unmapped.</summary>
        public bool IsAttached => _subsurface != IntPtr.Zero;

        private WaylandSubsurface(WaylandQueue queue, IntPtr parent)
        {
            _queue = queue;
            _parent = parent;
        }

        /// <summary>
        /// Creates the surface on <paramref name="display"/> (Avalonia's own) as a sub-surface of
        /// <paramref name="parentSurface"/>, its parent for life.
        /// </summary>
        public static WaylandSubsurface Create(IntPtr display, IntPtr parentSurface)
        {
            if (parentSurface == IntPtr.Zero) throw new ArgumentException("The parent wl_surface is null.", nameof(parentSurface));
            var s = new WaylandSubsurface(WaylandQueue.Create(display), parentSurface);
            try
            {
                s.Build();
                s.Attach();
            }
            catch { s.Dispose(); throw; }
            return s;
        }

        private void Build()
        {
            // Every major compositor has wp_viewporter (KWin, Mutter, wlroots, Weston). Without it the swapchain would
            // need an integer buffer scale and a size that is a multiple of it, or the compositor ends the connection.
            _compositor = _queue.Bind(CompositorInterface, 4);
            _subcompositor = _queue.Bind(SubcompositorInterface, 1);
            _viewporter = _queue.Bind(ViewporterInterface, 1);

            WlArgument* args = stackalloc WlArgument[2];
            args[0].P = IntPtr.Zero;
            Surface = NewObject(_compositor, CompositorCreateSurface, SurfaceInterface, args);

            // An empty input region: pointer events fall through to the Avalonia window under it.
            args[0].P = IntPtr.Zero;
            IntPtr region = NewObject(_compositor, CompositorCreateRegion, RegionInterface, args);
            args[0].P = region;
            Request(Surface, SurfaceSetInputRegion, args);
            Request(region, RegionDestroy, flags: MarshalFlagDestroy);

            args[0].P = IntPtr.Zero; args[1].P = Surface;
            _viewport = NewObject(_viewporter, ViewporterGetViewport, ViewportInterface, args);

            Request(Surface, SurfaceCommit);
            _queue.Flush();
        }

        /// <summary>
        /// Makes the surface a desynchronised sub-surface of its parent again (a no-op when it is one). It shows from the
        /// parent's next commit, with the position <see cref="Update"/> sends next.
        /// </summary>
        public void Attach()
        {
            if (_subsurface != IntPtr.Zero) return;
            WlArgument* args = stackalloc WlArgument[3];
            args[0].P = IntPtr.Zero; args[1].P = Surface; args[2].P = _parent;
            _subsurface = NewObject(_subcompositor, SubcompositorGetSubsurface, SubsurfaceInterface, args);
            Request(_subsurface, SubsurfaceSetDesync);
            // A new sub-surface starts at the parent's origin: the next Update sends the position again.
            _lastX = _lastY = int.MinValue;
            _queue.Flush();
        }

        /// <summary>
        /// Removes the sub-surface role, which unmaps the surface at once. The surface itself (and the swapchain on it)
        /// stays, so <see cref="Attach"/> can show it again.
        /// </summary>
        public void Detach()
        {
            if (_subsurface == IntPtr.Zero) return;
            Request(_subsurface, SubsurfaceDestroy, flags: MarshalFlagDestroy);
            _subsurface = IntPtr.Zero;
            _queue.Flush();
        }

        /// <summary>
        /// Places the sub-surface at <paramref name="x"/>,<paramref name="y"/> on the parent (surface-local logical pixels)
        /// and sizes it to <paramref name="width"/> x <paramref name="height"/> logical pixels. The position applies with
        /// the parent's next commit, the size with the next presented frame. A detached surface keeps only the size.
        /// Returns whether the position changed, so the caller can make the parent commit.
        /// </summary>
        public bool Update(int x, int y, int width, int height)
        {
            WlArgument* args = stackalloc WlArgument[2];
            bool changed = false, moved = false;
            if (_subsurface != IntPtr.Zero && (x != _lastX || y != _lastY))
            {
                args[0].I = x; args[1].I = y;
                Request(_subsurface, SubsurfaceSetPosition, args);
                _lastX = x; _lastY = y;
                changed = moved = true;
            }
            width = Math.Max(1, width); height = Math.Max(1, height);
            if (width != _lastW || height != _lastH)
            {
                args[0].I = width; args[1].I = height;
                Request(_viewport, ViewportSetDestination, args);
                _lastW = width; _lastH = height;
                changed = true;
            }
            // Surface events (enter, leave, preferred scale) have no listener; drain them so the private queue stays empty.
            _queue.DispatchPending();
            if (changed) _queue.Flush();
            return moved;
        }

        /// <summary>Destroys the surface and every object made for it. The swapchain on it must be gone first.</summary>
        public void Dispose()
        {
            if (_viewport != IntPtr.Zero) { Request(_viewport, ViewportDestroy, flags: MarshalFlagDestroy); _viewport = IntPtr.Zero; }
            Detach();
            if (Surface != IntPtr.Zero) { Request(Surface, SurfaceDestroy, flags: MarshalFlagDestroy); Surface = IntPtr.Zero; }
            // wl_compositor has no destroy request: drop the client proxy.
            if (_viewporter != IntPtr.Zero) { Request(_viewporter, ViewporterDestroy, flags: MarshalFlagDestroy); _viewporter = IntPtr.Zero; }
            if (_subcompositor != IntPtr.Zero) { Request(_subcompositor, SubcompositorDestroy, flags: MarshalFlagDestroy); _subcompositor = IntPtr.Zero; }
            if (_compositor != IntPtr.Zero) { wl_proxy_destroy(_compositor); _compositor = IntPtr.Zero; }
            _queue.Dispose();
        }

        /// <summary>wp_viewporter and wp_viewport (version 1), neither of which sends events; returns wp_viewport.</summary>
        private static IntPtr DescribeViewportInterfaces()
        {
            IntPtr viewport = NewInterface("wp_viewport", 1);
            var none = Array.Empty<IntPtr>();
            SetMessages(ViewporterInterface, new[]
            {
                new Message("destroy", "", none),
                new Message("get_viewport", "no", new[] { viewport, SurfaceInterface }),
            }, Array.Empty<Message>());
            SetMessages(viewport, new[]
            {
                new Message("destroy", "", none),
                new Message("set_source", "ffff", new IntPtr[4]),
                new Message("set_destination", "ii", new IntPtr[2]),
            }, Array.Empty<Message>());
            return viewport;
        }
    }
}
