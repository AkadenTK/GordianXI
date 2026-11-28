// src/Gordian.App/Graphics/WaylandWindowIcon.cs
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Gordian.Core.Diagnostics;
using Microsoft.Win32.SafeHandles;
using static Gordian.App.Graphics.WaylandInterop;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// The GordianXI icon on every window on Avalonia's Wayland backend (#687). A Wayland window has no icon of its own:
    /// the compositor shows the icon of the desktop file named by the window's app id, and with none installed (a portable
    /// build) KDE shows its generic Wayland icon. Avalonia.Wayland 12.2 ignores <see cref="Window.Icon"/>, so this sets
    /// the icon itself through <c>xdg_toplevel_icon_v1</c>: one icon for the process, from <c>Assets/gordian.png</c> at
    /// 256 and 64 pixels in <c>wl_shm</c> buffers, assigned to each window as it opens. The icon and its buffers live as
    /// long as the process (the protocol forbids destroying a buffer before its icon). A compositor without the
    /// protocol (GNOME's Mutter, for one) keeps showing the desktop file's icon.
    /// Protocol referenced from wayland-protocols staging/xdg-toplevel-icon/xdg-toplevel-icon-v1.xml and the Wayland
    /// protocol specification for wl_shm (https://gitlab.freedesktop.org/wayland/wayland-protocols,
    /// https://wayland.freedesktop.org/docs/html/apa.html).
    /// </summary>
    [SupportedOSPlatform("linux")]
    internal static unsafe class WaylandWindowIcon
    {
        // Request opcodes, in protocol declaration order.
        private const uint ManagerCreateIcon = 1;
        private const uint ManagerSetIcon = 2;
        private const uint IconAddBuffer = 2;
        private const uint ShmCreatePool = 0;
        private const uint ShmPoolCreateBuffer = 0;
        private const uint ShmPoolDestroy = 1;

        /// <summary><c>wl_shm.format.argb8888</c>: premultiplied, little-endian B, G, R, A bytes.</summary>
        private const uint FormatArgb8888 = 0;

        private static readonly int[] IconSizes = { 256, 64 };

        private static readonly IntPtr ShmInterface = Export("wl_shm_interface");
        private static readonly IntPtr ShmPoolInterface = Export("wl_shm_pool_interface");
        private static readonly IntPtr BufferInterface = Export("wl_buffer_interface");

        // xdg_toplevel_icon_v1 is not in libwayland-client: its two interfaces are described here, once per process.
        private static readonly IntPtr ManagerInterface = NewInterface("xdg_toplevel_icon_manager_v1", 1);
        private static readonly IntPtr IconInterface = DescribeIconInterfaces();

        private static WaylandQueue? _queue;
        private static IntPtr _manager;
        private static IntPtr _icon;
        private static bool _unavailable;

        /// <summary>
        /// Gives <paramref name="window"/> the GordianXI icon when it runs on Wayland; called as it opens. A window's
        /// <c>xdg_toplevel</c> exists from its construction, but a window shown again after <c>Hide</c> gets a new one
        /// only once <c>Show</c> has run, so a window without one is tried once more after that. UI thread only.
        /// </summary>
        public static void Apply(Window window) => Apply(window, tryAgainLater: true);

        private static void Apply(Window window, bool tryAgainLater)
        {
            if (_unavailable || !AvaloniaWaylandHandles.IsWayland(window)) return;
            if (!AvaloniaWaylandHandles.TryGetToplevel(window, out IntPtr display, out IntPtr toplevel, out string error))
            {
                if (tryAgainLater) Dispatcher.UIThread.Post(() => Apply(window, tryAgainLater: false), DispatcherPriority.Background);
                else GordianLog.Debug(LogCategories.App, $"Wayland window icon: no xdg_toplevel for '{window.Title}' ({error}).");
                return;
            }
            try
            {
                if (_icon == IntPtr.Zero && !CreateIcon(display)) return;
                WlArgument* args = stackalloc WlArgument[2];
                args[0].P = toplevel;
                args[1].P = _icon;
                // Applied with the window's next commit, which its first frame makes.
                Request(_manager, ManagerSetIcon, args);
                _queue!.Flush();
            }
            catch (Exception ex)
            {
                _unavailable = true;
                GordianLog.Warn(LogCategories.App, $"Wayland window icon: could not be set ({ex.Message}); windows keep the compositor's default icon.");
            }
        }

        private static bool CreateIcon(IntPtr display)
        {
            _queue = WaylandQueue.Create(display);
            if (!_queue.Has("xdg_toplevel_icon_manager_v1"))
            {
                _unavailable = true;
                GordianLog.Info(LogCategories.App, "Wayland window icon: the compositor has no xdg_toplevel_icon_manager_v1; windows show its default icon.");
                _queue.Dispose();
                _queue = null;
                return false;
            }
            _manager = _queue.Bind(ManagerInterface, 1);
            IntPtr shm = _queue.Bind(ShmInterface, 1);

            WlArgument* args = stackalloc WlArgument[6];
            args[0].P = IntPtr.Zero;
            _icon = NewObject(_manager, ManagerCreateIcon, IconInterface, args);
            using (var source = new Bitmap(AssetLoader.Open(new Uri("avares://GordianXI/Assets/gordian.png"))))
            {
                foreach (int size in IconSizes)
                {
                    args[0].P = Buffer(shm, source, size);
                    args[1].I = 1;
                    Request(_icon, IconAddBuffer, args);
                }
            }
            // The pools are gone and the buffers keep their memory; wl_shm itself is no longer needed.
            wl_proxy_destroy(shm);
            _queue.Flush();
            GordianLog.Debug(LogCategories.App, "Wayland window icon: created from Assets/gordian.png.");
            return true;
        }

        /// <summary>A <paramref name="size"/>-pixel square <c>wl_buffer</c> holding <paramref name="source"/>, kept for the process.</summary>
        private static IntPtr Buffer(IntPtr shm, Bitmap source, int size)
        {
            int stride = size * 4, length = stride * size;
            byte[] pixels = Pixels(source, size);
            using SafeFileHandle fd = MemoryFile(length);
            RandomAccess.Write(fd, pixels, 0);

            WlArgument* args = stackalloc WlArgument[6];
            args[0].P = IntPtr.Zero; args[1].I = (int)fd.DangerousGetHandle(); args[2].I = length;
            // libwayland duplicates the descriptor as it sends the request, so ours closes when this returns.
            IntPtr pool = NewObject(shm, ShmCreatePool, ShmPoolInterface, args);
            args[0].P = IntPtr.Zero; args[1].I = 0; args[2].I = size; args[3].I = size; args[4].I = stride; args[5].U = FormatArgb8888;
            IntPtr buffer = NewObject(pool, ShmPoolCreateBuffer, BufferInterface, args);
            Request(pool, ShmPoolDestroy, flags: MarshalFlagDestroy);
            _queue!.Flush();
            return buffer;
        }

        /// <summary><paramref name="source"/> scaled to <paramref name="size"/> pixels, as premultiplied B, G, R, A bytes.</summary>
        private static byte[] Pixels(Bitmap source, int size)
        {
            using var scaled = source.CreateScaledBitmap(new PixelSize(size, size), BitmapInterpolationMode.HighQuality);
            var pixels = new byte[size * size * 4];
            fixed (byte* p = pixels) scaled.CopyPixels(new PixelRect(0, 0, size, size), (IntPtr)p, pixels.Length, size * 4);
            bool rgba = scaled.Format == PixelFormats.Rgba8888;
            bool premultiplied = scaled.AlphaFormat != AlphaFormat.Unpremul;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                if (rgba) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
                if (premultiplied) continue;
                int a = pixels[i + 3];
                pixels[i] = (byte)(pixels[i] * a / 255);
                pixels[i + 1] = (byte)(pixels[i + 1] * a / 255);
                pixels[i + 2] = (byte)(pixels[i + 2] * a / 255);
            }
            return pixels;
        }

        /// <summary>An anonymous in-memory file of <paramref name="length"/> bytes (<c>memfd_create</c>).</summary>
        private static SafeFileHandle MemoryFile(int length)
        {
            int fd = memfd_create("gordianxi-icon", MfdCloexec);
            if (fd < 0) throw new InvalidOperationException($"memfd_create failed (errno {Marshal.GetLastPInvokeError()}).");
            var handle = new SafeFileHandle(fd, ownsHandle: true);
            if (ftruncate(fd, length) != 0)
            {
                handle.Dispose();
                throw new InvalidOperationException($"ftruncate failed (errno {Marshal.GetLastPInvokeError()}).");
            }
            return handle;
        }

        private const uint MfdCloexec = 1;

        [DllImport("libc", SetLastError = true)] private static extern int memfd_create(string name, uint flags);
        [DllImport("libc", SetLastError = true)] private static extern int ftruncate(int fd, long length);

        /// <summary>
        /// xdg_toplevel_icon_manager_v1 and xdg_toplevel_icon_v1 (version 1); returns the icon interface. The manager
        /// sends icon_size and done as soon as it is bound, so both events are declared.
        /// </summary>
        private static IntPtr DescribeIconInterfaces()
        {
            IntPtr icon = NewInterface("xdg_toplevel_icon_v1", 1);
            var none = Array.Empty<IntPtr>();
            SetMessages(ManagerInterface, new[]
            {
                new Message("destroy", "", none),
                new Message("create_icon", "n", new[] { icon }),
                // The xdg_toplevel argument's interface is left out: libwayland checks object types only on new objects.
                new Message("set_icon", "o?o", new[] { IntPtr.Zero, icon }),
            }, new[]
            {
                new Message("icon_size", "i", new IntPtr[1]),
                new Message("done", "", none),
            });
            SetMessages(icon, new[]
            {
                new Message("destroy", "", none),
                new Message("set_name", "s", new IntPtr[1]),
                new Message("add_buffer", "oi", new[] { BufferInterface, IntPtr.Zero }),
            }, Array.Empty<Message>());
            return icon;
        }
    }
}
