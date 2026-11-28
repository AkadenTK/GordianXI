// src/Gordian.App/Graphics/WaylandSubsurface.cs
using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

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
    /// the swapchain keeps presenting to it. Every object lives on a private event queue, never on Avalonia's, and every
    /// request is made on the UI thread.
    /// </para>
    /// Protocol (wl_registry, wl_compositor, wl_subcompositor, wl_surface, wl_region, wl_subsurface, wp_viewporter) referenced
    /// from the Wayland protocol specification (https://wayland.freedesktop.org/docs/html/apa.html) and wayland-protocols
    /// viewporter.xml (https://gitlab.freedesktop.org/wayland/wayland-protocols).
    /// </summary>
    [SupportedOSPlatform("linux")]
    internal sealed unsafe class WaylandSubsurface : IDisposable
    {
        private const string Lib = "libwayland-client.so.0";
        private const uint MarshalFlagDestroy = 1;

        // Request opcodes, in protocol declaration order.
        private const uint DisplayGetRegistry = 1;
        private const uint RegistryBind = 0;
        private const uint CompositorCreateSurface = 0;
        private const uint CompositorCreateRegion = 1;
        private const uint SubcompositorGetSubsurface = 1;
        private const uint SurfaceDestroy = 0;
        private const uint SurfaceSetInputRegion = 5;
        private const uint SurfaceCommit = 6;
        private const uint SurfaceSetBufferScale = 8;
        private const uint RegionDestroy = 0;
        private const uint SubsurfaceDestroy = 0;
        private const uint SubsurfaceSetPosition = 1;
        private const uint SubsurfaceSetDesync = 5;
        private const uint ViewporterGetViewport = 1;
        private const uint ViewportDestroy = 0;
        private const uint ViewportSetDestination = 2;

        [StructLayout(LayoutKind.Explicit, Size = 8)]
        private struct WlArgument
        {
            [FieldOffset(0)] public int I;
            [FieldOffset(0)] public uint U;
            [FieldOffset(0)] public IntPtr P;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WlMessage
        {
            public IntPtr Name;
            public IntPtr Signature;
            public IntPtr Types;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WlInterface
        {
            public IntPtr Name;
            public int Version;
            public int MethodCount;
            public IntPtr Methods;
            public int EventCount;
            public IntPtr Events;
        }

        [DllImport(Lib)] private static extern IntPtr wl_display_create_queue(IntPtr display);
        [DllImport(Lib)] private static extern void wl_event_queue_destroy(IntPtr queue);
        [DllImport(Lib)] private static extern IntPtr wl_proxy_create_wrapper(IntPtr proxy);
        [DllImport(Lib)] private static extern void wl_proxy_wrapper_destroy(IntPtr wrapper);
        [DllImport(Lib)] private static extern void wl_proxy_set_queue(IntPtr proxy, IntPtr queue);
        [DllImport(Lib)] private static extern uint wl_proxy_get_version(IntPtr proxy);
        [DllImport(Lib)] private static extern int wl_proxy_add_listener(IntPtr proxy, IntPtr implementation, IntPtr data);
        [DllImport(Lib)] private static extern void wl_proxy_destroy(IntPtr proxy);
        [DllImport(Lib)] private static extern IntPtr wl_proxy_marshal_array_flags(IntPtr proxy, uint opcode, IntPtr iface, uint version, uint flags, WlArgument* args);
        [DllImport(Lib)] private static extern int wl_display_roundtrip_queue(IntPtr display, IntPtr queue);
        [DllImport(Lib)] private static extern int wl_display_dispatch_queue_pending(IntPtr display, IntPtr queue);
        [DllImport(Lib)] private static extern int wl_display_flush(IntPtr display);

        private static readonly IntPtr LibHandle = NativeLibrary.Load(Lib);
        private static readonly IntPtr RegistryInterface = NativeLibrary.GetExport(LibHandle, "wl_registry_interface");
        private static readonly IntPtr CompositorInterface = NativeLibrary.GetExport(LibHandle, "wl_compositor_interface");
        private static readonly IntPtr SubcompositorInterface = NativeLibrary.GetExport(LibHandle, "wl_subcompositor_interface");
        private static readonly IntPtr SurfaceInterface = NativeLibrary.GetExport(LibHandle, "wl_surface_interface");
        private static readonly IntPtr RegionInterface = NativeLibrary.GetExport(LibHandle, "wl_region_interface");
        private static readonly IntPtr SubsurfaceInterface = NativeLibrary.GetExport(LibHandle, "wl_subsurface_interface");

        // wp_viewporter is not in libwayland-client: its two interfaces are described here, once per process.
        private static readonly IntPtr ViewportInterface = BuildViewportInterfaces(out ViewporterInterface);
        private static readonly IntPtr ViewporterInterface;

        // The registry listener table: global, global_remove.
        private static readonly IntPtr RegistryListener = BuildRegistryListener();

        private readonly IntPtr _display;
        private IntPtr _queue;
        private IntPtr _displayWrapper;
        private IntPtr _registry;
        private IntPtr _compositor;
        private IntPtr _subcompositor;
        private IntPtr _viewporter;
        private IntPtr _viewport;
        private IntPtr _subsurface;
        private IntPtr _parent;
        private int _lastX = int.MinValue, _lastY = int.MinValue, _lastW, _lastH, _bufferScale = 1;
        private GCHandle _self;

        // Filled by the registry listener during the first roundtrip.
        private uint _compositorName, _compositorVersion, _subcompositorName, _viewporterName;

        /// <summary>The <c>wl_surface*</c> to hand to <c>SwapchainSource.CreateWayland</c>.</summary>
        public IntPtr Surface { get; private set; }

        /// <summary>Whether <c>wp_viewporter</c> is available (otherwise an integer buffer scale is used).</summary>
        public bool HasViewport => _viewport != IntPtr.Zero;

        /// <summary>Whether the surface is a sub-surface of a parent now (shown), rather than unmapped.</summary>
        public bool IsAttached => _subsurface != IntPtr.Zero;

        private WaylandSubsurface(IntPtr display) => _display = display;

        /// <summary>
        /// Creates the surface on <paramref name="display"/> (Avalonia's own) and attaches it to
        /// <paramref name="parentSurface"/>.
        /// </summary>
        public static WaylandSubsurface Create(IntPtr display, IntPtr parentSurface)
        {
            if (display == IntPtr.Zero) throw new ArgumentException("The wl_display is null.", nameof(display));
            if (parentSurface == IntPtr.Zero) throw new ArgumentException("The parent wl_surface is null.", nameof(parentSurface));
            var s = new WaylandSubsurface(display);
            try
            {
                s.Build();
                s.Attach(parentSurface);
            }
            catch { s.Dispose(); throw; }
            return s;
        }

        private void Build()
        {
            _queue = wl_display_create_queue(_display);
            _displayWrapper = wl_proxy_create_wrapper(_display);
            wl_proxy_set_queue(_displayWrapper, _queue);

            WlArgument* args = stackalloc WlArgument[4];
            args[0].P = IntPtr.Zero;
            _registry = wl_proxy_marshal_array_flags(_displayWrapper, DisplayGetRegistry, RegistryInterface, 1, 0, args);
            // The registry keeps sending global add/remove events for its lifetime (drained by Update), so the listener's
            // handle lives until Dispose has destroyed the registry.
            _self = GCHandle.Alloc(this);
            wl_proxy_add_listener(_registry, RegistryListener, GCHandle.ToIntPtr(_self));
            if (wl_display_roundtrip_queue(_display, _queue) < 0) throw new InvalidOperationException("wl_display_roundtrip_queue failed.");
            if (_compositorName == 0) throw new InvalidOperationException("The compositor has no wl_compositor.");
            if (_subcompositorName == 0) throw new InvalidOperationException("The compositor has no wl_subcompositor.");

            _compositor = Bind(_compositorName, CompositorInterface, Math.Min(_compositorVersion, 4u));
            _subcompositor = Bind(_subcompositorName, SubcompositorInterface, 1);
            if (_viewporterName != 0) _viewporter = Bind(_viewporterName, ViewporterInterface, 1);

            args[0].P = IntPtr.Zero;
            Surface = wl_proxy_marshal_array_flags(_compositor, CompositorCreateSurface, SurfaceInterface, wl_proxy_get_version(_compositor), 0, args);

            // An empty input region: pointer events fall through to the Avalonia window under it.
            args[0].P = IntPtr.Zero;
            IntPtr region = wl_proxy_marshal_array_flags(_compositor, CompositorCreateRegion, RegionInterface, wl_proxy_get_version(_compositor), 0, args);
            args[0].P = region;
            wl_proxy_marshal_array_flags(Surface, SurfaceSetInputRegion, IntPtr.Zero, 0, 0, args);
            wl_proxy_marshal_array_flags(region, RegionDestroy, IntPtr.Zero, 0, MarshalFlagDestroy, null);

            if (_viewporter != IntPtr.Zero)
            {
                args[0].P = IntPtr.Zero; args[1].P = Surface;
                _viewport = wl_proxy_marshal_array_flags(_viewporter, ViewporterGetViewport, ViewportInterface, 1, 0, args);
            }

            wl_proxy_marshal_array_flags(Surface, SurfaceCommit, IntPtr.Zero, 0, 0, null);
            wl_display_flush(_display);
        }

        /// <summary>
        /// Makes the surface a desynchronised sub-surface of <paramref name="parentSurface"/>; a no-op when it already is
        /// one of that parent. A surface attached elsewhere is detached first. It shows from the parent's next commit,
        /// with the position <see cref="Update"/> sends next.
        /// </summary>
        public void Attach(IntPtr parentSurface)
        {
            if (parentSurface == IntPtr.Zero) throw new ArgumentException("The parent wl_surface is null.", nameof(parentSurface));
            if (_subsurface != IntPtr.Zero && _parent == parentSurface) return;
            Detach();
            WlArgument* args = stackalloc WlArgument[3];
            args[0].P = IntPtr.Zero; args[1].P = Surface; args[2].P = parentSurface;
            _subsurface = wl_proxy_marshal_array_flags(_subcompositor, SubcompositorGetSubsurface, SubsurfaceInterface, 1, 0, args);
            wl_proxy_marshal_array_flags(_subsurface, SubsurfaceSetDesync, IntPtr.Zero, 0, 0, null);
            _parent = parentSurface;
            // A new sub-surface starts at the parent's origin: the next Update sends the position again.
            _lastX = _lastY = int.MinValue;
            wl_display_flush(_display);
        }

        /// <summary>
        /// Removes the sub-surface role, which unmaps the surface at once. The surface itself (and the swapchain on it)
        /// stays, so <see cref="Attach"/> can show it again.
        /// </summary>
        public void Detach()
        {
            if (_subsurface == IntPtr.Zero) return;
            wl_proxy_marshal_array_flags(_subsurface, SubsurfaceDestroy, IntPtr.Zero, 0, MarshalFlagDestroy, null);
            _subsurface = IntPtr.Zero;
            _parent = IntPtr.Zero;
            wl_display_flush(_display);
        }

        private IntPtr Bind(uint name, IntPtr iface, uint version)
        {
            WlArgument* args = stackalloc WlArgument[4];
            args[0].U = name;
            args[1].P = ((WlInterface*)iface)->Name;
            args[2].U = version;
            args[3].P = IntPtr.Zero;
            return wl_proxy_marshal_array_flags(_registry, RegistryBind, iface, version, 0, args);
        }

        /// <summary>
        /// Places the sub-surface at <paramref name="x"/>,<paramref name="y"/> on the parent (surface-local logical pixels)
        /// and sizes it to <paramref name="width"/> x <paramref name="height"/> logical pixels. The position applies with
        /// the parent's next commit, the size with the next presented frame. A detached surface keeps only the size.
        /// Returns whether the position changed, so the caller can make the parent commit.
        /// </summary>
        public bool Update(int x, int y, int width, int height, double scale)
        {
            WlArgument* args = stackalloc WlArgument[2];
            bool changed = false, moved = false;
            if (_subsurface != IntPtr.Zero && (x != _lastX || y != _lastY))
            {
                args[0].I = x; args[1].I = y;
                wl_proxy_marshal_array_flags(_subsurface, SubsurfaceSetPosition, IntPtr.Zero, 0, 0, args);
                _lastX = x; _lastY = y;
                changed = moved = true;
            }
            width = Math.Max(1, width); height = Math.Max(1, height);
            if (_viewport != IntPtr.Zero)
            {
                if (width != _lastW || height != _lastH)
                {
                    args[0].I = width; args[1].I = height;
                    wl_proxy_marshal_array_flags(_viewport, ViewportSetDestination, IntPtr.Zero, 0, 0, args);
                    _lastW = width; _lastH = height;
                    changed = true;
                }
            }
            else
            {
                int bufferScale = Math.Max(1, (int)Math.Round(scale));
                if (bufferScale != _bufferScale)
                {
                    args[0].I = bufferScale;
                    wl_proxy_marshal_array_flags(Surface, SurfaceSetBufferScale, IntPtr.Zero, 0, 0, args);
                    _bufferScale = bufferScale;
                    changed = true;
                }
            }
            // Surface events (enter, leave, preferred scale) have no listener; drain them so the private queue stays empty.
            wl_display_dispatch_queue_pending(_display, _queue);
            if (changed) wl_display_flush(_display);
            return moved;
        }

        /// <summary>Destroys the surface and every object made for it. The swapchain on it must be gone first.</summary>
        public void Dispose()
        {
            if (_viewport != IntPtr.Zero) { wl_proxy_marshal_array_flags(_viewport, ViewportDestroy, IntPtr.Zero, 0, MarshalFlagDestroy, null); _viewport = IntPtr.Zero; }
            if (_subsurface != IntPtr.Zero) { wl_proxy_marshal_array_flags(_subsurface, SubsurfaceDestroy, IntPtr.Zero, 0, MarshalFlagDestroy, null); _subsurface = IntPtr.Zero; _parent = IntPtr.Zero; }
            if (Surface != IntPtr.Zero) { wl_proxy_marshal_array_flags(Surface, SurfaceDestroy, IntPtr.Zero, 0, MarshalFlagDestroy, null); Surface = IntPtr.Zero; }
            // wl_compositor and wp_viewporter (destroy only) and wl_subcompositor: drop the client proxies.
            if (_viewporter != IntPtr.Zero) { wl_proxy_marshal_array_flags(_viewporter, 0, IntPtr.Zero, 0, MarshalFlagDestroy, null); _viewporter = IntPtr.Zero; }
            if (_subcompositor != IntPtr.Zero) { wl_proxy_marshal_array_flags(_subcompositor, 0, IntPtr.Zero, 0, MarshalFlagDestroy, null); _subcompositor = IntPtr.Zero; }
            if (_compositor != IntPtr.Zero) { wl_proxy_destroy(_compositor); _compositor = IntPtr.Zero; }
            if (_registry != IntPtr.Zero) { wl_proxy_destroy(_registry); _registry = IntPtr.Zero; }
            if (_self.IsAllocated) _self.Free();
            if (_displayWrapper != IntPtr.Zero) { wl_proxy_wrapper_destroy(_displayWrapper); _displayWrapper = IntPtr.Zero; }
            if (_display != IntPtr.Zero) wl_display_flush(_display);
            if (_queue != IntPtr.Zero) { wl_event_queue_destroy(_queue); _queue = IntPtr.Zero; }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static void OnGlobal(IntPtr data, IntPtr registry, uint name, byte* iface, uint version)
        {
            if (data == IntPtr.Zero || GCHandle.FromIntPtr(data).Target is not WaylandSubsurface self) return;
            string? n = Marshal.PtrToStringUTF8((IntPtr)iface);
            switch (n)
            {
                case "wl_compositor": self._compositorName = name; self._compositorVersion = version; break;
                case "wl_subcompositor": self._subcompositorName = name; break;
                case "wp_viewporter": self._viewporterName = name; break;
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static void OnGlobalRemove(IntPtr data, IntPtr registry, uint name) { }

        private static IntPtr BuildRegistryListener()
        {
            var table = (IntPtr*)NativeMemory.Alloc((nuint)(2 * sizeof(IntPtr)));
            table[0] = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, byte*, uint, void>)&OnGlobal;
            table[1] = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, uint, void>)&OnGlobalRemove;
            return (IntPtr)table;
        }

        private static IntPtr Utf8(string s)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(s + "\0");
            var p = (byte*)NativeMemory.Alloc((nuint)bytes.Length);
            bytes.CopyTo(new Span<byte>(p, bytes.Length));
            return (IntPtr)p;
        }

        /// <summary>wp_viewporter and wp_viewport (version 1), as libwayland-client's generated tables would describe them.</summary>
        private static IntPtr BuildViewportInterfaces(out IntPtr viewporter)
        {
            var viewport = (WlInterface*)NativeMemory.AllocZeroed((nuint)sizeof(WlInterface));
            var viewporterIface = (WlInterface*)NativeMemory.AllocZeroed((nuint)sizeof(WlInterface));

            var nullTypes = (IntPtr*)NativeMemory.AllocZeroed((nuint)(4 * sizeof(IntPtr)));
            var getViewportTypes = (IntPtr*)NativeMemory.AllocZeroed((nuint)(2 * sizeof(IntPtr)));
            getViewportTypes[0] = (IntPtr)viewport;
            getViewportTypes[1] = SurfaceInterface;

            var viewporterMethods = (WlMessage*)NativeMemory.AllocZeroed((nuint)(2 * sizeof(WlMessage)));
            viewporterMethods[0] = new WlMessage { Name = Utf8("destroy"), Signature = Utf8(""), Types = (IntPtr)nullTypes };
            viewporterMethods[1] = new WlMessage { Name = Utf8("get_viewport"), Signature = Utf8("no"), Types = (IntPtr)getViewportTypes };
            *viewporterIface = new WlInterface { Name = Utf8("wp_viewporter"), Version = 1, MethodCount = 2, Methods = (IntPtr)viewporterMethods };

            var viewportMethods = (WlMessage*)NativeMemory.AllocZeroed((nuint)(3 * sizeof(WlMessage)));
            viewportMethods[0] = new WlMessage { Name = Utf8("destroy"), Signature = Utf8(""), Types = (IntPtr)nullTypes };
            viewportMethods[1] = new WlMessage { Name = Utf8("set_source"), Signature = Utf8("ffff"), Types = (IntPtr)nullTypes };
            viewportMethods[2] = new WlMessage { Name = Utf8("set_destination"), Signature = Utf8("ii"), Types = (IntPtr)nullTypes };
            *viewport = new WlInterface { Name = Utf8("wp_viewport"), Version = 1, MethodCount = 3, Methods = (IntPtr)viewportMethods };

            viewporter = (IntPtr)viewporterIface;
            return (IntPtr)viewport;
        }
    }
}
