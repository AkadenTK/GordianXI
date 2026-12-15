// tests/Gordian.App.Tests/Graphics/VulkanGpuPassTimerTests.cs
using System;
using System.Diagnostics;
using Gordian.App.Graphics;
using NeoVeldrid;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// The performance overlay's GPU pass timings on Vulkan (#381): timestamp queries on a headless device, read without
    /// waiting. Skipped without a Vulkan driver.
    /// </summary>
    public class VulkanGpuPassTimerTests
    {
        [Fact]
        public void VulkanPassTimer_ReportsPassTimes()
        {
            GraphicsDevice gd;
            try
            {
                if (!GraphicsDevice.IsBackendSupported(GraphicsBackend.Vulkan)) return;
                gd = GraphicsDeviceFactory.Create(GraphicsBackend.Vulkan, SharedGraphicsDevice.CreateOptions(debug: false, vsync: false));
            }
            catch
            {
                return; // no Vulkan driver here
            }
            try
            {
                var factory = gd.ResourceFactory;
                using var color = factory.CreateTexture(TextureDescription.Texture2D(1024, 1024, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.RenderTarget));
                using var framebuffer = factory.CreateFramebuffer(new FramebufferDescription(null, color));
                using var cl = factory.CreateCommandList();
                void Pass()
                {
                    cl.Begin();
                    cl.SetFramebuffer(framebuffer);
                    cl.ClearColorTarget(0, RgbaFloat.CornflowerBlue);
                    cl.End();
                    gd.SubmitCommands(cl);
                }

                using var timer = GpuPassTimer.Create(gd);
                Assert.True(timer.IsSupported, timer.Description);
                Assert.Equal("Vulkan timestamp queries", timer.Description);

                Span<float> passes = stackalloc float[GpuPassTimer.PassCount];
                Assert.False(timer.TryReadLatest(passes));
                // The stamps are the GPU's clock, so a pass also counts the time the GPU spends on other processes between
                // its marks: with other test hosts and game clients on the GPU one came back at 2.1 s (#1184). No fixed
                // ceiling holds, but every stamp of a frame lands between the frame's first submit and the wait for idle
                // that ends it, so the passes together never take longer than the longest such frame did on the CPU.
                var clock = new Stopwatch();
                double longestFrameMs = 0;
                bool read = false;
                for (int frame = 0; frame < 100 && !read; frame++)
                {
                    clock.Restart();
                    timer.BeginFrame();
                    timer.BeginPass(ViewportPass.Scene);
                    Pass();
                    timer.EndPass(ViewportPass.Scene);
                    Pass();
                    timer.EndPass(ViewportPass.StockUi);
                    timer.EndPass(ViewportPass.Overlay);
                    timer.EndFrame();
                    gd.WaitForIdle();
                    longestFrameMs = Math.Max(longestFrameMs, clock.Elapsed.TotalMilliseconds);
                    read = timer.TryReadLatest(passes);
                }
                Assert.True(read, $"no pass times from '{gd.DeviceName}'");
                float total = 0;
                foreach (float ms in passes)
                {
                    Assert.True(ms >= 0, $"a negative pass time: {ms} ms");
                    total += ms;
                }
                // 1 ms and 1 % for the two clocks' rounding and drift.
                Assert.True(total <= longestFrameMs * 1.01 + 1,
                    $"passes {string.Join(" + ", passes.ToArray())} ms add up to more than the longest frame, {longestFrameMs:0.###} ms");
            }
            finally
            {
                gd.WaitForIdle();
                gd.Dispose();
            }
        }
    }
}
