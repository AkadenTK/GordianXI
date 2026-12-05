// tests/Gordian.App.Tests/Graphics/GraphicsDeviceFactoryTests.cs
using System;
using System.Linq;
using System.Reflection;
using System.Runtime;
using Gordian.App.Graphics;
using NeoVeldrid;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// The garbage collector's no-GC mode is process-wide, so the tests that look at it run alone (a collection without
    /// parallelization runs after every other one).
    /// </summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class NoGcRegionCollection
    {
        public const string Name = "NoGcRegion";
    }

    /// <summary>
    /// Every graphics device is made by <see cref="GraphicsDeviceFactory"/>, which creates a Vulkan device with garbage
    /// collection held off (#771: a collection during NeoVeldrid's <c>vkCreateDevice</c> made the Vulkan loader abort
    /// the test host). The Vulkan cases return early without a Vulkan driver.
    /// </summary>
    [Collection(NoGcRegionCollection.Name)]
    public sealed class GraphicsDeviceFactoryTests
    {
        [Fact]
        public void OnlyTheFactoryCreatesDevices()
        {
            var creators = typeof(GraphicsDevice)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name.StartsWith("Create", StringComparison.Ordinal) && m.ReturnType == typeof(GraphicsDevice))
                .ToList();
            Assert.Contains(creators, m => m.Name == nameof(GraphicsDevice.CreateVulkan));

            var callers = new[] { typeof(GraphicsDeviceFactory).Assembly, typeof(GraphicsDeviceFactoryTests).Assembly }
                .SelectMany(a => creators.SelectMany(c => TypeDependencyScanner.FindCallers(a, c)))
                .Distinct()
                .ToList();

            Assert.NotEmpty(callers);
            string factory = typeof(GraphicsDeviceFactory).FullName + ".";
            var others = callers.Where(c => !c.StartsWith(factory, StringComparison.Ordinal)).OrderBy(c => c, StringComparer.Ordinal).ToList();
            Assert.True(others.Count == 0,
                "Create graphics devices through GraphicsDeviceFactory.Create (#771), not GraphicsDevice.Create*:\n  " + string.Join("\n  ", others));
        }

        [Fact]
        public void NoGcBudget_FallsBackToASmallerOne_WhenTheRuntimeRefusesTheLargest()
        {
            long[] sizes = GraphicsDeviceFactory.VulkanNoGcBudgetsBytes;
            Assert.Equal(sizes[0], GraphicsDeviceFactory.FirstBudgetThatStarts(_ => true));
            Assert.Equal(sizes[1], GraphicsDeviceFactory.FirstBudgetThatStarts(b => b < sizes[0]));
            Assert.Equal(sizes[^1], GraphicsDeviceFactory.FirstBudgetThatStarts(b => b == sizes[^1]));
            Assert.Equal(0, GraphicsDeviceFactory.FirstBudgetThatStarts(_ => false));
            Assert.True(sizes.SequenceEqual(sizes.OrderByDescending(b => b)), "largest first");
        }

        [Fact]
        public void VulkanDevice_LeavesGarbageCollectionAsItWas()
        {
            var gd = FrameUploadRingTests.TryCreateDevice(GraphicsBackend.Vulkan);
            if (gd == null) return;
            gd.Dispose();

            Assert.NotEqual(GCLatencyMode.NoGCRegion, GCSettings.LatencyMode);
            // The factory ended its region: another one starts.
            Assert.True(GC.TryStartNoGCRegion(1024 * 1024));
            GC.EndNoGCRegion();
        }

        [Fact]
        public void VulkanDevice_IsCreatedInsideARegionSomethingElseStarted()
        {
            Assert.True(GC.TryStartNoGCRegion(16L * 1024 * 1024));
            GraphicsDevice? gd;
            try
            {
                gd = FrameUploadRingTests.TryCreateDevice(GraphicsBackend.Vulkan);
                // The open region already holds collection off; asking for a second one would have ended it.
                if (gd != null) Assert.Equal(GCLatencyMode.NoGCRegion, GCSettings.LatencyMode);
            }
            finally
            {
                try { GC.EndNoGCRegion(); } catch (InvalidOperationException) { /* the budget ran out */ }
            }
            gd?.Dispose();
        }
    }
}
