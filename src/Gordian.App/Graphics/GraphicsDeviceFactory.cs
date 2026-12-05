// src/Gordian.App/Graphics/GraphicsDeviceFactory.cs
using System;
using System.Runtime;
using Gordian.Core.Diagnostics;
using NeoVeldrid;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// Creates every NeoVeldrid <see cref="GraphicsDevice"/> in the process, the app's and the tests' alike, so a Vulkan
    /// device is never created while the garbage collector can run (#771).
    /// <para>
    /// NeoVeldrid 1.3.1's <c>VkGraphicsDevice.CreateLogicalDevice</c> points <c>ppEnabledExtensionNames</c> into a managed
    /// <c>ExtensionProperties[]</c> that it pins only while it fills the list, then calls <c>vkCreateDevice</c> after the
    /// pin has ended (the same in its main branch on 2026-12-05). A garbage collection in between can move the array, so
    /// the loader reads other memory as extension names, <c>vkCreateDevice</c> fails ("Failed to validate extensions in
    /// list"), NeoVeldrid ignores the result in its release build, and the next call, <c>vkGetDeviceQueue</c> on the null
    /// device, makes the Vulkan loader abort the process ("vkGetDeviceQueue: Invalid device"; exit 134 on Linux,
    /// 0xC0000409 on Windows). Parallel tests allocate enough to hit that window in about one run in three (NVIDIA
    /// RTX 3070, 2026-12-05); a 512 KB gen0 budget made every run abort and a 1 GB one none.
    /// </para>
    /// <para>
    /// A Vulkan device is therefore created inside a no-GC region (<see cref="GC.TryStartNoGCRegion(long)"/>), one at a
    /// time since the process has only one such region. Creating one takes 100-170 ms and allocates about 300 KB; the
    /// budget (<see cref="VulkanNoGcBudgetsBytes"/>) leaves the rest for whatever the other threads allocate meanwhile. Direct3D 11 devices are created as
    /// they are. The region can go once a NeoVeldrid release keeps the array pinned through <c>vkCreateDevice</c>.
    /// </para>
    /// <para>
    /// Nothing else calls <c>GraphicsDevice.Create*</c> (<c>GraphicsDeviceFactoryTests.OnlyTheFactoryCreatesDevices</c>).
    /// </para>
    /// </summary>
    public static class GraphicsDeviceFactory
    {
        /// <summary>
        /// What the whole process may allocate while a Vulkan device is created before a collection runs anyway and the
        /// device is exposed to the race again, largest first. The app's runtime (server GC with dynamic adaptation)
        /// refused a first 256 MB region in two launches of three with "not enough memory" while 128 MB down to 1 MB
        /// started right after, and a second 256 MB one did too (Linux, 2026-12-05); the smallest is still about 50 times
        /// what the device itself allocates.
        /// </summary>
        internal static readonly long[] VulkanNoGcBudgetsBytes = { 256L * 1024 * 1024, 64L * 1024 * 1024, 16L * 1024 * 1024 };

        private static readonly object s_vulkanGate = new();

        /// <summary>
        /// A device for <paramref name="backend"/>, with a main swapchain when <paramref name="swapchain"/> is given.
        /// Throws <see cref="PlatformNotSupportedException"/> for a backend GordianXI does not use.
        /// </summary>
        public static GraphicsDevice Create(GraphicsBackend backend, GraphicsDeviceOptions options, SwapchainDescription? swapchain = null)
        {
            return backend switch
            {
                GraphicsBackend.Direct3D11 => swapchain is { } d3dSwapchain ? GraphicsDevice.CreateD3D11(options, d3dSwapchain) : GraphicsDevice.CreateD3D11(options),
                GraphicsBackend.Vulkan => CreateVulkan(options, swapchain),
                _ => throw new PlatformNotSupportedException($"Backend {backend} is not supported.")
            };
        }

        private static GraphicsDevice CreateVulkan(GraphicsDeviceOptions options, SwapchainDescription? swapchain)
        {
            lock (s_vulkanGate)
            {
                bool inRegion = TryStartNoGcRegion();
                try
                {
                    return swapchain is { } vkSwapchain ? GraphicsDevice.CreateVulkan(options, vkSwapchain) : GraphicsDevice.CreateVulkan(options);
                }
                finally
                {
                    if (inRegion) EndNoGcRegion();
                }
            }
        }

        /// <summary>
        /// Starts the region; false when none was started. A region something else started already holds collection
        /// off, and is left alone: asking for a second one fails, and the runtime then ends the open one too.
        /// </summary>
        private static bool TryStartNoGcRegion()
        {
            if (GCSettings.LatencyMode == GCLatencyMode.NoGCRegion) return false;
            try
            {
                long budget = FirstBudgetThatStarts(GC.TryStartNoGCRegion);
                if (budget != 0)
                {
                    GordianLog.Info(LogCategories.Graphics, $"Creating the Vulkan device with garbage collection held off ({budget / (1024 * 1024)} MB budget, #771).");
                    return true;
                }
                GordianLog.Warn(LogCategories.Graphics, "Could not hold off garbage collection while creating the Vulkan device (#771).");
            }
            catch (InvalidOperationException ex)
            {
                GordianLog.Warn(LogCategories.Graphics, $"Could not hold off garbage collection while creating the Vulkan device (#771): {ex.Message}");
            }
            return false;
        }

        /// <summary>
        /// The first of <see cref="VulkanNoGcBudgetsBytes"/> that <paramref name="tryStart"/> starts a region with, or 0
        /// when it starts none. A refused start leaves no region behind, so the next size can be asked for at once.
        /// </summary>
        internal static long FirstBudgetThatStarts(Func<long, bool> tryStart)
        {
            foreach (long budget in VulkanNoGcBudgetsBytes)
            {
                if (tryStart(budget)) return budget;
            }
            return 0;
        }

        /// <summary>
        /// Ends the region. It throws when the region has already ended, which happens when the process allocated more
        /// than the budget: a collection may then have run while the device was created.
        /// </summary>
        private static void EndNoGcRegion()
        {
            try { GC.EndNoGCRegion(); }
            catch (InvalidOperationException ex)
            {
                GordianLog.Warn(LogCategories.Graphics, $"Garbage collection resumed while the Vulkan device was being created (#771): {ex.Message}");
            }
        }
    }
}
