// src/Gordian.App/Graphics/AvaloniaWaylandHandles.cs
using System;
using System.Reflection;
using Avalonia.Controls;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// PROTOTYPE (Wayland viewport spike): reads the <c>wl_display*</c> and <c>wl_surface*</c> behind an Avalonia window on
    /// Avalonia's Wayland backend, which exposes neither (its window <c>Handle</c> is null and it hosts no native controls).
    /// This walks internal members of Avalonia.Wayland 12.2 (<c>WindowBaseImpl.SurfaceProxy</c> to the worker-side
    /// <c>WSurface</c>, then NWayland's public <c>WlProxy.Handle</c>), so any Avalonia update can break it; it then returns
    /// false and the viewport stays blank rather than crashing.
    /// </summary>
    internal static class AvaloniaWaylandHandles
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>Whether <paramref name="topLevel"/> runs on Avalonia's Wayland backend.</summary>
        public static bool IsWayland(TopLevel topLevel) =>
            topLevel.PlatformImpl?.GetType().Namespace?.StartsWith("Avalonia.Wayland", StringComparison.Ordinal) == true;

        /// <summary>Reads the window's display and surface, or explains in <paramref name="error"/> why it could not.</summary>
        public static bool TryGet(TopLevel topLevel, out IntPtr display, out IntPtr surface, out string error)
        {
            display = surface = IntPtr.Zero;
            try
            {
                object? impl = topLevel.PlatformImpl;
                if (impl == null) { error = "no platform implementation"; return false; }

                object? proxy = FindProperty(impl.GetType(), "SurfaceProxy")?.GetValue(impl);
                if (proxy == null) { error = $"{impl.GetType().Name}.SurfaceProxy is null"; return false; }

                // Each generated proxy keeps its worker-side target in a private _target field.
                object? wsurface = FindField(proxy.GetType(), "_target")?.GetValue(proxy);
                if (wsurface == null) { error = $"{proxy.GetType().Name}._target is null"; return false; }

                object? wlSurface = FindProperty(wsurface.GetType(), "WlSurface")?.GetValue(wsurface);
                object? wlDisplay = FindProperty(wsurface.GetType(), "CurrentDisplay")?.GetValue(wsurface);
                if (wlSurface == null || wlDisplay == null) { error = "the surface or display is not created yet"; return false; }

                surface = ProxyHandle(wlSurface);
                display = ProxyHandle(wlDisplay);
                error = surface == IntPtr.Zero || display == IntPtr.Zero ? "a native handle is null" : "";
                return error.Length == 0;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static IntPtr ProxyHandle(object proxy) =>
            FindProperty(proxy.GetType(), "Handle")?.GetValue(proxy) is IntPtr p ? p : IntPtr.Zero;

        // Walks the type and its bases, taking the most derived declaration (proxies hide ProxyTarget with `new`).
        private static PropertyInfo? FindProperty(Type? type, string name)
        {
            for (; type != null; type = type.BaseType)
                if (type.GetProperty(name, Any | BindingFlags.DeclaredOnly) is { } p) return p;
            return null;
        }

        private static FieldInfo? FindField(Type? type, string name)
        {
            for (; type != null; type = type.BaseType)
                if (type.GetField(name, Any | BindingFlags.DeclaredOnly) is { } f) return f;
            return null;
        }
    }
}
