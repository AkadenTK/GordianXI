// src/Gordian.Engine/Audio/FootwearCache.cs
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Tables;
using Gordian.Core.World;

namespace Gordian.Engine.Audio
{
    /// <summary>
    /// The footstep digits and movement type of each actor (#40), read from its DAT on a worker and cached per file: a
    /// character's feet item, else a creature's own model DAT (xi-tools <c>docs/sounds/footsteps.md</c> §3,
    /// https://github.com/vekien/xi-tools). Unknown until the DAT is read; meanwhile <see cref="FootwearInfo.Default"/>
    /// digits, and for a creature an unset movement type (no footprints), as for a creature with no Info section (xim's
    /// default InfoDefinition). The step sounds and the footprints share one cache (<see cref="Shared"/>); a rider's steps
    /// sound as its mount's (<see cref="OfSteps"/>).
    /// </summary>
    public sealed class FootwearCache
    {
        private readonly ConcurrentDictionary<int, FootwearInfo> _byFile = new();
        private int _generation = -1;

        /// <summary>A file not read yet, or without an Info section: the default digits, no movement type.</summary>
        private static readonly FootwearInfo Unread = FootwearInfo.Default with { MovementType = FootwearInfo.Unset };

        /// <summary>The cache the step sounds and the footprints share.</summary>
        public static FootwearCache Shared { get; } = new();

        /// <summary>
        /// What the actor's steps sound as: its mount's own model while it rides, else its footwear (<see cref="Of"/>).
        /// Retail on LandSandBoat, West Ronfaure's grass, 2026-12-23 (#1250): a chocobo (<c>ROM/169/11</c>, digits <c>k1</c>)
        /// plays 130006 and a raptor (<c>r2</c>) 140006, whatever the rider wears.
        /// </summary>
        public FootwearInfo OfSteps(WorldEntity entity, ResourceManager? resources)
        {
            int mountFile = MountModels.StepFileId(entity.DrawnMount);
            return resources is null || mountFile <= 0 ? Of(entity, resources) : Read(mountFile, resources);
        }

        /// <summary>
        /// The actor's own footwear, also while it rides: a character's feet item (a character walks: its race sets the
        /// movement type), a creature's model DAT; the default digits while the DAT is read or when it has none.
        /// </summary>
        public FootwearInfo Of(WorldEntity entity, ResourceManager? resources)
        {
            if (resources is null)
            {
                return FootwearInfo.Default;
            }

            int fileId;
            bool character = false;
            var appearance = entity.DrawnAppearance;
            ushort face = appearance.FaceModel;
            var race = (CharacterRace)((face >> 8) & 0xFF);
            if (race != CharacterRace.Unknown)
            {
                character = true;
                ushort feet = (ushort)(appearance.Feet & 0x0FFF);
                if (!CharacterEquipmentResolver.TryResolveGearFileId(race, CharacterSlot.Feet, feet, out fileId))
                {
                    return FootwearInfo.Default;
                }
            }
            else if (appearance.ModelId != 0)
            {
                fileId = CharacterEquipmentResolver.GetMonsterFileId(appearance.ModelId);
                if (fileId <= 0)
                {
                    return Unread;
                }
            }
            else
            {
                return Unread;
            }

            FootwearInfo info = Read(fileId, resources);
            return character ? info with { MovementType = FootwearInfo.Walking } : info;
        }

        /// <summary>A model DAT's digits; <see cref="Unread"/> while a worker reads it.</summary>
        private FootwearInfo Read(int fileId, ResourceManager resources)
        {
            // A VFS reload (#374) reads every file again.
            int generation = resources.CacheGeneration;
            if (generation != _generation)
            {
                _generation = generation;
                _byFile.Clear();
            }

            if (!_byFile.TryGetValue(fileId, out FootwearInfo info) && _byFile.TryAdd(fileId, Unread))
            {
                StartRead(fileId, resources);
                info = Unread;
            }

            return info;
        }

        /// <summary>Reads a DAT on a worker. Apart from <see cref="Read"/>, whose hits run every frame, so those allocate no closure.</summary>
        private void StartRead(int fileId, ResourceManager resources) => _ = Task.Run(() =>
        {
            byte[]? dat = resources.LoadDatBytesByFileId(fileId);
            if (dat is not null && FootwearInfo.TryRead(dat, out FootwearInfo read))
            {
                _byFile[fileId] = read;
            }
        });
    }
}
