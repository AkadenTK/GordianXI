// src/Gordian.App/Graphics/WaylandQueue.cs
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// A private event queue on Avalonia's <c>wl_display</c> with its own <c>wl_registry</c>, so our objects and their
    /// events never touch Avalonia's queue (#687). Objects bound here, and the objects they create, stay on this queue.
    /// Used on the UI thread only; Avalonia's Wayland thread reads the display, so <see cref="DispatchPending"/> only
    /// drains what it has read for us. Protocol (wl_display, wl_registry) referenced from the Wayland protocol
    /// specification (https://wayland.freedesktop.org/docs/html/apa.html).
    /// </summary>
    [SupportedOSPlatform("linux")]
    internal sealed unsafe class WaylandQueue : IDisposable
    {
        private const uint DisplayGetRegistry = 1;
        private const uint RegistryBind = 0;

        private static readonly IntPtr RegistryInterface = WaylandInterop.Export("wl_registry_interface");

        // The registry listener table: global, global_remove.
        private static readonly IntPtr RegistryListener = BuildRegistryListener();

        private readonly Dictionary<string, (uint Name, uint Version)> _globals = new();
        private IntPtr _queue;
        private IntPtr _wrapper;
        private IntPtr _registry;
        private GCHandle _self;

        /// <summary>Avalonia's <c>wl_display*</c>.</summary>
        public IntPtr Display { get; }

        private WaylandQueue(IntPtr display) => Display = display;

        /// <summary>Makes the queue and lists the compositor's globals (one roundtrip).</summary>
        public static WaylandQueue Create(IntPtr display)
        {
            if (display == IntPtr.Zero) throw new ArgumentException("The wl_display is null.", nameof(display));
            var q = new WaylandQueue(display);
            try
            {
                q._queue = WaylandInterop.wl_display_create_queue(display);
                q._wrapper = WaylandInterop.wl_proxy_create_wrapper(display);
                WaylandInterop.wl_proxy_set_queue(q._wrapper, q._queue);
                WaylandInterop.WlArgument* args = stackalloc WaylandInterop.WlArgument[1];
                args[0].P = IntPtr.Zero;
                q._registry = WaylandInterop.wl_proxy_marshal_array_flags(q._wrapper, DisplayGetRegistry, RegistryInterface, 1, 0, args);
                // The registry sends global add/remove events for its lifetime, so the handle lives until Dispose.
                q._self = GCHandle.Alloc(q);
                WaylandInterop.wl_proxy_add_listener(q._registry, RegistryListener, GCHandle.ToIntPtr(q._self));
                q.Roundtrip();
            }
            catch { q.Dispose(); throw; }
            return q;
        }

        /// <summary>Whether the compositor offers <paramref name="interfaceName"/>.</summary>
        public bool Has(string interfaceName) => _globals.ContainsKey(interfaceName);

        /// <summary>
        /// Binds the global for <paramref name="iface"/> at its version, but no higher than <paramref name="maxVersion"/>.
        /// Throws when the compositor does not offer it.
        /// </summary>
        public IntPtr Bind(IntPtr iface, uint maxVersion)
        {
            IntPtr namePtr = ((WaylandInterop.WlInterface*)iface)->Name;
            string name = Marshal.PtrToStringUTF8(namePtr) ?? "";
            if (!_globals.TryGetValue(name, out var global)) throw new InvalidOperationException($"The compositor has no {name}.");
            uint version = Math.Min(global.Version, maxVersion);
            WaylandInterop.WlArgument* args = stackalloc WaylandInterop.WlArgument[4];
            args[0].U = global.Name;
            args[1].P = namePtr;
            args[2].U = version;
            args[3].P = IntPtr.Zero;
            return WaylandInterop.wl_proxy_marshal_array_flags(_registry, RegistryBind, iface, version, 0, args);
        }

        /// <summary>Waits until the compositor has handled every request sent so far, and dispatches its replies.</summary>
        public void Roundtrip()
        {
            if (WaylandInterop.wl_display_roundtrip_queue(Display, _queue) < 0)
                throw new InvalidOperationException("wl_display_roundtrip_queue failed.");
        }

        /// <summary>Dispatches the events already read for this queue (objects without a listener drop theirs).</summary>
        public void DispatchPending() => WaylandInterop.wl_display_dispatch_queue_pending(Display, _queue);

        /// <summary>Sends the requests made so far.</summary>
        public void Flush() => WaylandInterop.wl_display_flush(Display);

        /// <summary>Destroys the registry and the queue. Objects made on it must be destroyed first.</summary>
        public void Dispose()
        {
            if (_registry != IntPtr.Zero) { WaylandInterop.wl_proxy_destroy(_registry); _registry = IntPtr.Zero; }
            if (_self.IsAllocated) _self.Free();
            if (_wrapper != IntPtr.Zero) { WaylandInterop.wl_proxy_wrapper_destroy(_wrapper); _wrapper = IntPtr.Zero; }
            Flush();
            if (_queue != IntPtr.Zero) { WaylandInterop.wl_event_queue_destroy(_queue); _queue = IntPtr.Zero; }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static void OnGlobal(IntPtr data, IntPtr registry, uint name, byte* iface, uint version)
        {
            if (data == IntPtr.Zero || GCHandle.FromIntPtr(data).Target is not WaylandQueue self) return;
            if (Marshal.PtrToStringUTF8((IntPtr)iface) is { } n) self._globals[n] = (name, version);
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
    }
}
