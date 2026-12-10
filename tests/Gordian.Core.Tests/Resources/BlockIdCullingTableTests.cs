// tests/Gordian.Core.Tests/Resources/BlockIdCullingTableTests.cs
using System.Linq;
using System.Numerics;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Models;
using Xunit;

namespace Gordian.Core.Tests.Resources
{
    /// <summary>
    /// Records with a BlockID (door leaves, lift parts, generator-bound objects) are outside the client's quad-tree pass,
    /// so no culling table hides them (#751, xi-tools docs/zone/format.md "BlockID").
    /// </summary>
    public class BlockIdCullingTableTests
    {
        private static string GameDirectory => RetailData.GameDirectory ?? string.Empty;

        [Theory]
        [InlineData("_6f7", true)] // door leaf
        [InlineData("@6l1", true)] // lift part
        [InlineData("ent1", true)] // generator-bound
        [InlineData("", false)]
        public void IgnoresCullingTables_WhenTheRecordHasABlockId(string blockId, bool expected)
        {
            var placement = new ZonePlacement("mesh", default, default, default, 100f, BlockId: blockId);
            Assert.Equal(expected, placement.IgnoresCullingTables);
        }

        /// <summary>
        /// Northern San d'Oria's embassy door <c>_6f7</c> (the issue's spot, <c>!pos -44.472 -2 36.263 231</c>): the table
        /// of the street floor in front of it does not list its two leaves (records 1447 / 1448), which hid the door from
        /// outside while the room's table, which lists them, showed it from inside.
        /// </summary>
        [Fact]
        public void NorthernSandOriaEmbassyDoor_IsHiddenByNoCullingTable()
        {
            RetailData.SkipIfMissing();
            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();
            Assert.True(rm.TryLoadZone(231, out var zone, out _));

            var leaves = zone!.DoorLeaves["_6f7"];
            Assert.Equal(2, leaves.Count);
            int street = zone.Collision!.CullingTableUnder(new Vector3(-42.0f, -3.5f, 36.0f), 30.0f);
            int room = zone.Collision.CullingTableUnder(new Vector3(-48.0f, -3.5f, 36.0f), 30.0f);
            Assert.True(street >= 0 && room >= 0 && street != room, $"street table {street}, room table {room}");
            Assert.All(leaves, leaf =>
            {
                Assert.False(zone.CullingTables!.IsListed(street, leaf.Placement.RecordIndex));
                Assert.True(zone.CullingTables.IsListed(room, leaf.Placement.RecordIndex));
                Assert.All(leaf.Submeshes, mesh => Assert.Equal(-1, mesh.Visibility.Record));
            });
        }

        /// <summary>
        /// Western Adoulin's culling tables list none of its 32 door leaves; every leaf and every lift part of the city
        /// zones is free of the tables, while ordinary placements keep their record.
        /// </summary>
        [Theory]
        [InlineData(231)] // Northern San d'Oria
        [InlineData(237)] // Metalworks: lifts
        [InlineData(256)] // Western Adoulin
        public void DoorLeavesAndLiftParts_AreFreeOfTheTables(int zoneId)
        {
            RetailData.SkipIfMissing();
            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();
            Assert.True(rm.TryLoadZone(zoneId, out var zone, out _));

            Assert.NotEmpty(zone!.DoorLeaves);
            Assert.All(zone.DoorLeaves.Values.SelectMany(l => l).SelectMany(l => l.Submeshes), m => Assert.Equal(-1, m.Visibility.Record));
            Assert.All(zone.MovingPlatformGroups.Values.SelectMany(p => p), m => Assert.Equal(-1, m.Visibility.Record));
            Assert.Contains(zone.MeshGroups, m => m.Visibility.Record >= 0);
        }
    }
}
