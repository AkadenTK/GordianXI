// tests/Gordian.App.Tests/Graphics/ZoneDoorRenderTests.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Gordian.App.Graphics;
using Gordian.Core.World;
using NeoVeldrid;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// Zone door leaves rendered offscreen (#751): Northern San d'Oria's embassy door <c>_6f7</c> shows its carved face
    /// from the street (<c>!pos -44.472 -2 36.263 231</c>), where the street floor's culling table does not list its
    /// leaves. The doorway must look the same with the culling tables on as with them off, from both sides. Runs on Vulkan
    /// (and Direct3D 11 on Windows); skipped without the game install or a driver. Set GORDIAN_UI_DUMP to a directory to
    /// write the frames.
    /// </summary>
    public class ZoneDoorRenderTests
    {
        private static string GameDirectory => RetailData.GameDirectory ?? string.Empty;
        private const uint Width = 640, Height = 480;
        private readonly ITestOutputHelper _out;
        public ZoneDoorRenderTests(ITestOutputHelper o) => _out = o;

        public static IEnumerable<object[]> Backends()
        {
            if (OperatingSystem.IsWindows()) yield return new object[] { GraphicsBackend.Direct3D11 };
            yield return new object[] { GraphicsBackend.Vulkan };
        }

        private static GraphicsDevice? TryCreateDevice(GraphicsBackend backend)
        {
            var options = SharedGraphicsDevice.CreateOptions(debug: false, vsync: false);
            try
            {
                if (!GraphicsDevice.IsBackendSupported(backend)) return null;
                return backend == GraphicsBackend.Vulkan ? GraphicsDevice.CreateVulkan(options) : GraphicsDevice.CreateD3D11(options);
            }
            catch
            {
                return null; // no driver for it here
            }
        }

        [Theory]
        [MemberData(nameof(Backends))]
        public void NorthernSandOriaEmbassyDoor_ShowsFromTheStreet(GraphicsBackend backend)
        {
            RetailData.SkipIfMissing();
            var rm = new Gordian.Core.Resources.ResourceManager(GameDirectory);
            rm.InitializeFileTable();
            var gd = TryCreateDevice(backend);
            Assert.SkipWhen(gd is null, $"No {backend} device here.");
            try
            {
                Assert.True(rm.TryLoadZone(231, out var zone, out var textures));
                var factory = gd!.ResourceFactory;
                using var color = factory.CreateTexture(TextureDescription.Texture2D(Width, Height, 1, 1, PixelFormat.R8_G8_B8_A8_UNorm, TextureUsage.RenderTarget | TextureUsage.Sampled));
                using var depth = factory.CreateTexture(TextureDescription.Texture2D(Width, Height, 1, 1, PixelFormat.R32_Float, TextureUsage.DepthStencil));
                using var framebuffer = factory.CreateFramebuffer(new FramebufferDescription(depth, color));
                var shared = new GpuSharedResources(gd);
                var renderer = new ZoneTerrainRenderer(shared, framebuffer.OutputDescription)
                {
                    World = new WorldState { CurrentZoneId = 231 },
                    EnableZoneEffects = false,
                    EnableWeatherClouds = false,
                };
                renderer.LoadZone(zone!, textures);
                var env = Gordian.Engine.Graphics.ZoneEnvironmentSettings.CreateDay();
                env.WeatherId = "fine";
                renderer.SkyDomeRenderer?.UpdateDome(env);

                // The doorway's middle in display space (-x, -y, z): the 0x36 box _6f7 is centred at (-45.09, -3.50, 36.01)
                // and faces internal +X, the street.
                var doorway = new Vector3(45.09f, 3.3f, 36.0f);
                byte[] Frame(float side, bool tables)
                {
                    renderer.EnableCullingTables = tables;
                    var camera = new Gordian.Engine.Graphics.ViewportCamera { FarClip = 5000f };
                    camera.SetEventView(doorway + new Vector3(side, 0.3f, 1.0f), doorway, 1.0f, 0f, Width / (float)Height);
                    for (int i = 0; i < FrameUploadRing.FramesInFlight + 1; i++)
                        renderer.Render(camera, env, 0f, Width, Height, entities: Array.Empty<WorldEntity>(), resourceManager: rm, present: false, targetFramebuffer: framebuffer);
                    gd.WaitForIdle();
                    return StockUiRendererTests.ReadBack(gd, color, Width, Height);
                }

                string? dump = Environment.GetEnvironmentVariable("GORDIAN_UI_DUMP");
                foreach (var (name, side) in new[] { ("street", -5.0f), ("room", 5.0f) })
                {
                    var culled = Frame(side, tables: true);
                    var all = Frame(side, tables: false);
                    if (dump is { Length: > 0 })
                    {
                        Directory.CreateDirectory(dump);
                        StockUiRendererTests.SavePng(Path.Combine(dump, $"door751_{backend}_{name}.png"), culled, (int)Width, (int)Height);
                        StockUiRendererTests.SavePng(Path.Combine(dump, $"door751_{backend}_{name}_no_tables.png"), all, (int)Width, (int)Height);
                    }
                    double difference = MeanDifference(culled, all, 240, 140, 400, 320);
                    _out.WriteLine($"{backend} {name}: doorway difference tables on/off {difference:F2}");
                    // Measured (Vulkan): 0.00 from both sides with the fix; 7.1 from the street before it (the room behind
                    // the empty doorway in place of the leaves).
                    Assert.True(difference < 1.0, $"the doorway from the {name} differs with the culling tables on: {difference:F2}");
                }
                renderer.Dispose();
                shared.Dispose();
            }
            finally
            {
                gd!.WaitForIdle();
                gd.Dispose();
            }
        }

        /// <summary>The mean per-channel difference (0-255) of two RGBA frames inside a pixel rectangle.</summary>
        private static double MeanDifference(byte[] a, byte[] b, int x0, int y0, int x1, int y1)
        {
            double sum = 0;
            for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                int i = ((y * (int)Width) + x) * 4;
                sum += Math.Abs(a[i] - b[i]) + Math.Abs(a[i + 1] - b[i + 1]) + Math.Abs(a[i + 2] - b[i + 2]);
            }
            return sum / ((x1 - x0) * (y1 - y0) * 3.0);
        }
    }
}
