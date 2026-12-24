// tests/Gordian.Engine.Tests/Audio/FootwearInfoTests.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Gordian.Engine.Audio;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Containers;
using Gordian.Core.Resources.Tables;
using Gordian.Core.World;
using Xunit;

namespace Gordian.Engine.Tests.Audio
{
    /// <summary>The footwear Info section digits that pick a footstep pointer (#40).</summary>
    public class FootwearInfoTests
    {
        private static string GameDirectory => RetailData.GameDirectory ?? string.Empty;
        private readonly ITestOutputHelper _output;

        public FootwearInfoTests(ITestOutputHelper output) => _output = output;

        [Fact]
        public void Retail_FeetDigitsNamePointersTheZoneHas()
        {
            RetailData.SkipIfMissing();

            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();
            byte[] zoneDat = rm.LoadDatBytesByFileId(ZoneDataLoader.GetZoneModelFileId(230))!;
            ZoneSoundTable table = ZoneSoundTable.Read(DatDirectoryTree.Build(zoneDat));
            var digits = new Dictionary<string, int>();
            int read = 0, matched = 0;
            foreach (CharacterRace race in new[] { CharacterRace.HumeMale, CharacterRace.TaruFemale, CharacterRace.Galka })
            {
                for (ushort model = 0; model < 120; model++)
                {
                    if (!CharacterEquipmentResolver.TryResolveGearFileId(race, CharacterSlot.Feet, model, out int fid))
                    {
                        continue;
                    }

                    byte[]? dat = rm.LoadDatBytesByFileId(fid);
                    if (dat is null || !FootwearInfo.TryRead(dat, out FootwearInfo info))
                    {
                        continue;
                    }

                    read++;
                    string key = $"{info.MovementChar}{info.ShakeFactor}";
                    digits[key] = digits.GetValueOrDefault(key) + 1;
                    if (table.FootstepSound(5, info.MovementChar, info.ShakeFactor, wet: false) != 0)
                    {
                        matched++;
                    }
                }
            }

            _output.WriteLine($"{read} feet DATs, {matched} with a stone pointer; digits: " +
                string.Join(", ", digits.OrderByDescending(d => d.Value).Select(d => $"{d.Key} x{d.Value}")));
            Assert.True(read > 50);
            Assert.True(matched >= read * 9 / 10, $"{matched} of {read}");
        }

        /// <summary>
        /// #1250: a rider's steps are its mount's, not its boots': on West Ronfaure's grass (terrain 2) retail plays 130006
        /// under a chocobo and 140006 under a raptor. Its own footwear, which the footprints follow, is unchanged.
        /// </summary>
        [Fact]
        public void Retail_ARidersStepsAreItsMounts()
        {
            RetailData.SkipIfMissing();

            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();
            byte[] zoneDat = rm.LoadDatBytesByFileId(ZoneDataLoader.GetZoneModelFileId(100))!;
            ZoneSoundTable table = ZoneSoundTable.Read(DatDirectoryTree.Build(zoneDat));
            var rider = new PlayerEntity(1, 1);
            rider.Appearance.GrapIdTable[0] = (int)CharacterRace.HumeMale << 8;
            var cache = new FootwearCache();
            FootwearInfo onFoot = cache.OfSteps(rider, rm);
            Assert.InRange(table.FootstepSound(2, onFoot.MovementChar, onFoot.ShakeFactor, wet: false), 100000, 119999);

            rider.Mount = MountAppearance.FromWire(MountAppearance.StatusChocobo, 0);
            Assert.Equal(130006, GrassStep());
            rider.Mount = MountAppearance.FromWire(MountAppearance.StatusMount, 34); // the Noble Chocobo
            Assert.Equal(130006, GrassStep());
            rider.Mount = MountAppearance.FromWire(MountAppearance.StatusMount, 2); // the raptor
            Assert.Equal(140006, GrassStep());
            rider.EventMount = MountAppearance.FromWire(MountAppearance.StatusChocobo, 0); // an event's chocobo
            Assert.Equal(130006, GrassStep());

            Assert.NotEqual('k', cache.Of(rider, rm).MovementChar);

            // The step sounds ask for every actor nearby on every frame: a DAT already read costs no garbage.
            cache.OfSteps(rider, rm);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) cache.OfSteps(rider, rm);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
            var child = new PlayerEntity(2, 2);
            child.Appearance.GrapIdTable[0] = (int)CharacterRace.GirlChild << 8;
            cache.OfSteps(child, rm);
            before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) cache.OfSteps(child, rm);
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

            // A worker reads the mount's DAT; until then its movement type is unset.
            int GrassStep()
            {
                FootwearInfo steps = default;
                Assert.True(SpinWait.SpinUntil(() => (steps = cache.OfSteps(rider, rm)).MovementType != FootwearInfo.Unset, 5000));
                return table.FootstepSound(2, steps.MovementChar, steps.ShakeFactor, wet: false);
            }
        }
    }
}
