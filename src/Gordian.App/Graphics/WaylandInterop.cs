// src/Gordian.App/Graphics/WaylandInterop.cs
using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// The libwayland-client calls and table layouts the Wayland viewport (<see cref="WaylandSubsurface"/>) and window icon
    /// (<see cref="WaylandWindowIcon"/>) make on Avalonia's own <c>wl_display</c> (#687). Interfaces libwayland-client does
    /// not export are described with <see cref="NewInterface"/> and <see cref="SetMessages"/>, as wayland-scanner's
    /// generated tables would describe them. Layouts referenced from wayland-client-core.h and wayland-util.h
    /// (https://gitlab.freedesktop.org/wayland/wayland).
    /// </summary>
    [SupportedOSPlatform("linux")]
    internal static unsafe class WaylandInterop
    {
        internal const string Lib = "libwayland-client.so.0";

        /// <summary><c>WL_MARSHAL_FLAG_DESTROY</c>: the request destroys the proxy.</summary>
        internal const uint MarshalFlagDestroy = 1;

        [StructLayout(LayoutKind.Explicit, Size = 8)]
        internal struct WlArgument
        {
            [FieldOffset(0)] public int I;
            [FieldOffset(0)] public uint U;
            [FieldOffset(0)] public IntPtr P;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct WlMessage
        {
            public IntPtr Name;
            public IntPtr Signature;
            public IntPtr Types;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct WlInterface
        {
            public IntPtr Name;
            public int Version;
            public int MethodCount;
            public IntPtr Methods;
            public int EventCount;
            public IntPtr Events;
        }

        /// <summary>A request or event of a described interface: its name, signature and one type per argument.</summary>
        internal readonly record struct Message(string Name, string Signature, IntPtr[] Types);

        [DllImport(Lib)] internal static extern IntPtr wl_display_create_queue(IntPtr display);
        [DllImport(Lib)] internal static extern void wl_event_queue_destroy(IntPtr queue);
        [DllImport(Lib)] internal static extern IntPtr wl_proxy_create_wrapper(IntPtr proxy);
        [DllImport(Lib)] internal static extern void wl_proxy_wrapper_destroy(IntPtr wrapper);
        [DllImport(Lib)] internal static extern void wl_proxy_set_queue(IntPtr proxy, IntPtr queue);
        [DllImport(Lib)] internal static extern uint wl_proxy_get_version(IntPtr proxy);
        [DllImport(Lib)] internal static extern int wl_proxy_add_listener(IntPtr proxy, IntPtr implementation, IntPtr data);
        [DllImport(Lib)] internal static extern void wl_proxy_destroy(IntPtr proxy);
        [DllImport(Lib)] internal static extern IntPtr wl_proxy_marshal_array_flags(IntPtr proxy, uint opcode, IntPtr iface, uint version, uint flags, WlArgument* args);
        [DllImport(Lib)] internal static extern int wl_display_roundtrip_queue(IntPtr display, IntPtr queue);
        [DllImport(Lib)] internal static extern int wl_display_dispatch_queue_pending(IntPtr display, IntPtr queue);
        [DllImport(Lib)] internal static extern int wl_display_flush(IntPtr display);

        private static readonly IntPtr LibHandle = NativeLibrary.Load(Lib);

        /// <summary>An interface libwayland-client exports, such as <c>wl_surface_interface</c>.</summary>
        internal static IntPtr Export(string symbol) => NativeLibrary.GetExport(LibHandle, symbol);

        /// <summary>Sends a request on <paramref name="proxy"/> with no new object.</summary>
        internal static void Request(IntPtr proxy, uint opcode, WlArgument* args = null, uint flags = 0) =>
            wl_proxy_marshal_array_flags(proxy, opcode, IntPtr.Zero, 0, flags, args);

        /// <summary>Sends a request on <paramref name="proxy"/> that creates an object of <paramref name="iface"/>.</summary>
        internal static IntPtr NewObject(IntPtr proxy, uint opcode, IntPtr iface, WlArgument* args) =>
            wl_proxy_marshal_array_flags(proxy, opcode, iface, wl_proxy_get_version(proxy), 0, args);

        /// <summary>An empty, process-lifetime interface, so interfaces that refer to each other can be described.</summary>
        internal static IntPtr NewInterface(string name, int version)
        {
            var iface = (WlInterface*)NativeMemory.AllocZeroed((nuint)sizeof(WlInterface));
            iface->Name = Utf8(name);
            iface->Version = version;
            return (IntPtr)iface;
        }

        /// <summary>
        /// Describes <paramref name="iface"/>'s requests and events. Every event the compositor can send must be listed:
        /// libwayland drops the whole connection on an event an interface does not declare.
        /// </summary>
        internal static void SetMessages(IntPtr iface, Message[] requests, Message[] events)
        {
            var i = (WlInterface*)iface;
            i->MethodCount = requests.Length;
            i->Methods = Messages(requests);
            i->EventCount = events.Length;
            i->Events = Messages(events);
        }

        private static IntPtr Messages(Message[] messages)
        {
            if (messages.Length == 0) return IntPtr.Zero;
            var table = (WlMessage*)NativeMemory.AllocZeroed((nuint)(messages.Length * sizeof(WlMessage)));
            for (int m = 0; m < messages.Length; m++)
            {
                var types = (IntPtr*)NativeMemory.AllocZeroed((nuint)(Math.Max(1, messages[m].Types.Length) * sizeof(IntPtr)));
                for (int t = 0; t < messages[m].Types.Length; t++) types[t] = messages[m].Types[t];
                table[m] = new WlMessage { Name = Utf8(messages[m].Name), Signature = Utf8(messages[m].Signature), Types = (IntPtr)types };
            }
            return (IntPtr)table;
        }

        // A NUL-terminated native copy for the interface tables, which live for the whole process.
        private static IntPtr Utf8(string s) => Marshal.StringToCoTaskMemUTF8(s);
    }
}
