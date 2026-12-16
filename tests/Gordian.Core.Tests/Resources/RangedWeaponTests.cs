// tests/Gordian.Core.Tests/Resources/RangedWeaponTests.cs
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using Gordian.Core.Animation;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Containers;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Core.Resources.Tables;
using Gordian.Core.Network.Packets;
using Xunit;

namespace Gordian.Core.Tests.Resources
{
    /// <summary>
    /// The ranged weapon (#158): part of a PC's model as weapon slot 2, hidden by the race base's <c>init</c> (<c>hwpc</c>),
    /// shown by the ranged routines (<c>calg</c> / <c>shlg</c> link <c>hwso</c>) while the RangeType's <c>lc&lt;NN&gt;</c> /
    /// <c>ls&lt;NN&gt;</c> clips carry its mount bone into the hand.
    /// </summary>
    public class RangedWeaponTests
    {
        private static string GameDirectory => RetailData.GameDirectory ?? string.Empty;
        private const float Tick = 1f / 60f;

        private static RawMotionRoutine R(string name, byte[] payload) => MotionRoutineDecoder.Decode(payload, name)!;

        private static byte[] Op(byte op, int dwords, int delay = 0, string reference = "")
        {
            var command = new byte[dwords * 4];
            command[0] = op;
            BinaryPrimitives.WriteUInt16LittleEndian(command.AsSpan(1), (ushort)dwords);
            BinaryPrimitives.WriteUInt16LittleEndian(command.AsSpan(4), (ushort)delay);
            if (reference.Length > 0) System.Text.Encoding.ASCII.GetBytes(reference).CopyTo(command, 8);
            return command;
        }

        private static byte[] ShowHide(int slot, bool hide)
        {
            var command = Op(0x75, 4);
            BinaryPrimitives.WriteUInt32LittleEndian(command.AsSpan(8), hide ? 1u : 0u);
            BinaryPrimitives.WriteUInt16LittleEndian(command.AsSpan(0x0C), (ushort)slot);
            return command;
        }

        /// <summary>The Hume male race base's ranged routines, shaped as in <c>ROM/27/82</c>.</summary>
        private static Dictionary<string, RawMotionRoutine> RangedRoutines()
        {
            return new Dictionary<string, RawMotionRoutine>
            {
                ["init"] = R("init", MotionRoutineBuilder.Routine(0, MotionRoutineBuilder.Link(0x03, "hwpc", 0))),
                ["calg"] = R("calg", MotionRoutineBuilder.Routine(0, Op(0x76, 3), MotionRoutineBuilder.Link(0x03, "hwso", 0))),
                ["shlg"] = R("shlg", MotionRoutineBuilder.Routine(1,
                    MotionRoutineBuilder.Link(0x03, "hwso", 0), Op(0x77, 3, delay: 1), MotionRoutineBuilder.Link(0x3B, "wash", 0))),
                ["lc06"] = R("lc06", MotionRoutineBuilder.Routine(800,
                    MotionRoutineBuilder.PlayClip("yu0?", 14, 116, 10, 10, 1),
                    MotionRoutineBuilder.Link(0x57, "lgin", 102),
                    MotionRoutineBuilder.PlayClip("yu1?", 0, 85, 0, 20, 8))),
                ["ls06"] = R("ls06", MotionRoutineBuilder.Routine(86,
                    MotionRoutineBuilder.Link(0x03, "hwso", 0),
                    MotionRoutineBuilder.PlayClip("yu2?", 4, 86, 0, 10, 1),
                    MotionRoutineBuilder.Link(0x57, "kalg", 26),
                    MotionRoutineBuilder.Link(0x03, "ldad", 38),
                    MotionRoutineBuilder.Link(0x57, "lgot", 0))),
                ["cabk"] = R("cabk", MotionRoutineBuilder.Routine(33,
                    MotionRoutineBuilder.Link(0x03, "hwmg", 0), MotionRoutineBuilder.PlayClip("mb0?", 0, 33, 16, 10, 63))),
                ["lc11"] = R("lc11", MotionRoutineBuilder.Routine(800,
                    ShowHide(2, false), ShowHide(1, true), ShowHide(0, true), MotionRoutineBuilder.PlayClip("gc0?", 0, 40, 20, 0, 1))),
            };
        }

        [Fact]
        public void RangedStartAndFinish_RunTheRangeTypesRoutines_AndShowTheRangedWeapon()
        {
            var routines = RangedRoutines();
            var built = MotionRoutineDecoder.BuildAll(routines, clip => clip.StartsWith("yu", StringComparison.Ordinal), rangeType: 6);

            var calg = built["calg"];
            Assert.Equal(["yu0", "yu1"], calg.Segments.Select(s => s.ClipName));
            Assert.True(calg.IsSustained);
            // hwso: ranged shown, sub and main hidden.
            Assert.Equal([new WeaponVisibilityChange(0, 2, false), new WeaponVisibilityChange(0, 1, true), new WeaponVisibilityChange(0, 0, true)],
                calg.WeaponChanges);

            var shlg = built["shlg"];
            Assert.Equal(["yu2"], shlg.Segments.Select(s => s.ClipName));
            Assert.Equal([30], shlg.HitTicks); // the ldad link, as a melee swing's dada
            Assert.Contains(new WeaponVisibilityChange(0, 2, false), shlg.WeaponChanges);
        }

        [Fact]
        public void RangedStart_WithoutARangeType_PlaysNothing()
        {
            var built = MotionRoutineDecoder.BuildAll(RangedRoutines(), _ => true);
            Assert.False(built.ContainsKey("calg"));
            Assert.Equal(string.Empty, MotionRoutineDecoder.RangedRoutineName(false, 0, -1));
            Assert.Equal("ls11", MotionRoutineDecoder.RangedRoutineName(true, 0, 11));
        }

        /// <summary>Op 0x76 / 0x77 with its kind at +0x08 (0 a ranged attack, 1 a song, 2 a geomancy spell).</summary>
        private static byte[] RangedOp(byte op, int kind, int delay = 0)
        {
            var command = Op(op, 3, delay);
            BinaryPrimitives.WriteUInt32LittleEndian(command.AsSpan(8), (uint)kind);
            return command;
        }

        /// <summary>
        /// #804: the kind picks the routines. A song sings <c>lc00</c> without an instrument and plays a wind or string one's
        /// <c>lc01</c> / <c>lc02</c>; a geomancy spell plays <c>lc10</c> without a handbell, a handbell's <c>lc11</c> with one.
        /// </summary>
        [Theory]
        [InlineData(0, -1, "")]
        [InlineData(0, 6, "lc06")]
        [InlineData(1, -1, "lc00")]
        [InlineData(1, 1, "lc01")]
        [InlineData(1, 2, "lc02")]
        [InlineData(1, 6, "lc00")]
        [InlineData(2, -1, "lc10")]
        [InlineData(2, 11, "lc11")]
        [InlineData(2, 2, "lc10")]
        [InlineData(3, 6, "")]
        public void RangedOps_KindAndRangeType_PickTheRoutine(int kind, int rangeType, string expected) =>
            Assert.Equal(expected, MotionRoutineDecoder.RangedRoutineName(false, kind, rangeType));

        /// <summary>
        /// #804: the song chant <c>caso</c> (0x76 kind 1, then the notes <c>ner5</c>) and geomancy's <c>cage</c> (kind 2) play
        /// their routines without a ranged weapon, as retail's race base reads.
        /// </summary>
        [Fact]
        public void SongAndGeomancyChants_PlayWithoutARangedWeapon()
        {
            var routines = new Dictionary<string, RawMotionRoutine>
            {
                ["caso"] = R("caso", MotionRoutineBuilder.Routine(0, RangedOp(0x76, 1), MotionRoutineBuilder.Link(0x03, "ner5", 0))),
                ["cage"] = R("cage", MotionRoutineBuilder.Routine(0, RangedOp(0x76, 2))),
                ["shso"] = R("shso", MotionRoutineBuilder.Routine(1, MotionRoutineBuilder.Link(0x03, "eis6", 0), RangedOp(0x77, 1, delay: 1),
                    MotionRoutineBuilder.Link(0x3B, "waso", 0))),
                ["lc00"] = R("lc00", MotionRoutineBuilder.Routine(114, MotionRoutineBuilder.PlayClip("sk1?", 114, 114, 0, 0, 8))),
                ["ls00"] = R("ls00", MotionRoutineBuilder.Routine(104, MotionRoutineBuilder.PlayClip("sk2?", 104, 104, 0, 0, 1))),
                ["lc10"] = R("lc10", MotionRoutineBuilder.Routine(800, MotionRoutineBuilder.Link(0x03, "negh", 0),
                    MotionRoutineBuilder.PlayClip("gh1?", 68, 68, 0, 20, 15))),
            };
            var built = MotionRoutineDecoder.BuildAll(routines, _ => true);
            Assert.True(built["caso"].IsSustained);
            Assert.Equal(["sk1"], built["caso"].Segments.Select(s => s.ClipName));
            Assert.Equal(["gh1"], built["cage"].Segments.Select(s => s.ClipName));
            Assert.Equal(["sk2"], built["shso"].Segments.Select(s => s.ClipName));

            // The effects walk follows the same ops: the chant's notes, geomancy's circle.
            Assert.Contains(RoutineEffectCollector.Collect(routines, "caso"), c => c.Routine == "ner5");
            Assert.Contains(RoutineEffectCollector.Collect(routines, "cage"), c => c.Routine == "negh");
            Assert.DoesNotContain(RoutineEffectCollector.Collect(routines, "cage", rangeType: 11), c => c.Routine == "negh");
        }

        /// <summary>
        /// The sound walk follows ops 0x76 / 0x77 into the routine their kind and the RangeType pick (#804): a ranged attack's
        /// bow draw (<c>lc06</c> runs the weapon's <c>lgin</c>), a song's <c>lc00</c>, geomancy's <c>lc10</c>.
        /// </summary>
        [Fact]
        public void SoundWalk_FollowsTheRangedOps()
        {
            var sound = MotionRoutineBuilder.Command(0x0A, 4, 0, 0, "snd0");
            var routines = new Dictionary<string, RawMotionRoutine>
            {
                ["calg"] = R("calg", MotionRoutineBuilder.Routine(0, RangedOp(0x76, 0, delay: 4))),
                ["caso"] = R("caso", MotionRoutineBuilder.Routine(0, RangedOp(0x76, 1))),
                ["cage"] = R("cage", MotionRoutineBuilder.Routine(0, RangedOp(0x76, 2))),
                ["lc06"] = R("lc06", MotionRoutineBuilder.Routine(800, MotionRoutineBuilder.Link(0x57, "lgin", 14))),
                ["lgin"] = RoutineSoundCollector.ResolveSoundIds(R("lgin", MotionRoutineBuilder.Routine(1, sound)), new Dictionary<string, int> { ["snd0"] = 6095 }),
                ["lc00"] = RoutineSoundCollector.ResolveSoundIds(R("lc00", MotionRoutineBuilder.Routine(114, sound)), new Dictionary<string, int> { ["snd0"] = 21004 }),
                ["lc10"] = RoutineSoundCollector.ResolveSoundIds(R("lc10", MotionRoutineBuilder.Routine(800, sound)), new Dictionary<string, int> { ["snd0"] = 5053 }),
            };
            Assert.Equal(new[] { (0, 6095) }, RoutineSoundCollector.Collect(routines, "calg", rangeType: 6).Select(c => (c.Tick, c.Choices[0])));
            Assert.Empty(RoutineSoundCollector.Collect(routines, "calg"));
            Assert.Equal(new[] { 21004 }, RoutineSoundCollector.Collect(routines, "caso").Select(c => c.Choices[0]));
            Assert.Equal(new[] { 5053 }, RoutineSoundCollector.Collect(routines, "cage").Select(c => c.Choices[0]));
        }

        /// <summary>
        /// A model variant per RangeType keeps its own sound and effect caches (#804): the base's song chant sings
        /// (<c>lc00</c>), a flute player's plays <c>lc01</c>, whichever was asked first.
        /// </summary>
        [Fact]
        public void RangedVariant_KeepsItsOwnSoundsAndEffects()
        {
            RawMotionRoutine Sounding(string name, string link, int id) => RoutineSoundCollector.ResolveSoundIds(
                R(name, MotionRoutineBuilder.Routine(100, MotionRoutineBuilder.Command(0x0A, 4, 0, 0, "snd0"), MotionRoutineBuilder.Link(0x03, link, 0))),
                new Dictionary<string, int> { ["snd0"] = id });
            var singer = new EntityModel { Name = "singer" };
            singer.RawMotionRoutines["caso"] = R("caso", MotionRoutineBuilder.Routine(0, RangedOp(0x76, 1)));
            singer.RawMotionRoutines["lc00"] = Sounding("lc00", "ner5", 21004);
            singer.RawMotionRoutines["lc01"] = Sounding("lc01", "sefl", 21001);
            singer.RebuildMotionRoutines();

            Assert.Equal(new[] { 21004 }, singer.GetRoutineSounds("caso").Select(c => c.Choices[0]));
            Assert.Equal(new[] { "ner5" }, singer.GetRoutineEffects("caso").Select(c => c.Routine));
            var flutist = EntityModel.WithRangedType(singer, 1);
            Assert.Equal(new[] { 21001 }, flutist.GetRoutineSounds("caso").Select(c => c.Choices[0]));
            Assert.Equal(new[] { "sefl" }, flutist.GetRoutineEffects("caso").Select(c => c.Routine));
            Assert.Equal(new[] { 21004 }, singer.GetRoutineSounds("caso").Select(c => c.Choices[0]));
        }

        /// <summary>
        /// A song's presentation reaches the caster's release through its <c>main</c>, and the release's op 0x77 picks the
        /// routine for the caster's RangeType there too: a flute player's <c>ls01</c> (which kills the flute), a bare
        /// singer's <c>ls00</c>, for the sounds and for the effects.
        /// </summary>
        [Fact]
        public void Presentation_ReachesTheReleaseForTheCastersRangeType()
        {
            RawMotionRoutine Sounding(string name, string link, int id) => RoutineSoundCollector.ResolveSoundIds(
                R(name, MotionRoutineBuilder.Routine(100, MotionRoutineBuilder.Command(0x0A, 4, 0, 0, "snd0"), MotionRoutineBuilder.Link(0x03, link, 0))),
                new Dictionary<string, int> { ["snd0"] = id });
            var singer = new EntityModel { Name = "singer" };
            singer.RawMotionRoutines["shso"] = R("shso", MotionRoutineBuilder.Routine(0, RangedOp(0x77, 1)));
            singer.RawMotionRoutines["ls00"] = Sounding("ls00", "eis6", 1000);
            singer.RawMotionRoutines["ls01"] = Sounding("ls01", "stfl", 1001);
            singer.RebuildMotionRoutines();
            byte[] dat = PresentationDatBuilder.Dat(PresentationDatBuilder.Routine("main", 100, MotionRoutineBuilder.Link(0x57, "shso", 0)));
            var song = new ActionMotionLibrary(id => id == 2801 ? dat : null).Resolve(ActionCategory.MagicFinish, 1, CharacterRace.Unknown)!;
            var flutist = EntityModel.WithRangedType(singer, 1);

            Assert.Equal(new[] { 1000 }, song.Motion!.GetSoundsOnModel(singer, ActionAsset.MainRoutine).Select(c => c.Choices[0]));
            Assert.Equal(new[] { 1001 }, song.Motion!.GetSoundsOnModel(flutist, ActionAsset.MainRoutine).Select(c => c.Choices[0]));
            Assert.Equal(new[] { "eis6" }, song.Motion!.GetEffectsOnModel(singer, ActionAsset.MainRoutine).Select(c => c.Routine));
            Assert.Equal(new[] { "stfl" }, song.Motion!.GetEffectsOnModel(flutist, ActionAsset.MainRoutine).Select(c => c.Routine));
        }

        [Fact]
        public void OwnShowHideOps_AndSharedLinks_AreWeaponChanges()
        {
            var built = MotionRoutineDecoder.BuildAll(RangedRoutines(), _ => true);
            Assert.Equal([new WeaponVisibilityChange(0, 0, true), new WeaponVisibilityChange(0, 1, true), new WeaponVisibilityChange(0, 2, true)],
                built["cabk"].WeaponChanges);
            Assert.Equal([new WeaponVisibilityChange(0, 2, false), new WeaponVisibilityChange(0, 1, true), new WeaponVisibilityChange(0, 0, true)],
                built["lc11"].WeaponChanges);
        }

        [Fact]
        public void InitLinkingHwpc_HidesTheRangedSlot()
        {
            Assert.Equal([2], EntityModelLoader.InitialHiddenWeaponSlots(RangedRoutines()).ToArray());
        }

        /// <summary>
        /// A gear part's own <c>init</c> runs beside the race base's (#1341): one with no weapon commands (a weapon's
        /// effect start) leaves the ranged weapon hidden, and only the slots it names itself change.
        /// </summary>
        [Fact]
        public void PartInit_KeepsTheRaceBasesHiddenRangedWeapon()
        {
            var raceBase = RangedRoutines();
            var effectsOnly = new[] { R("init", MotionRoutineBuilder.Routine(0, MotionRoutineBuilder.Link(0x03, "!w10", 0))), R("!w10", MotionRoutineBuilder.Routine(0)) };
            Assert.Equal(1 << 2, EntityModelLoader.HiddenWeaponSlotsAfterInit(1 << 2, effectsOnly, raceBase));

            var hidesItself = new[] { R("init", MotionRoutineBuilder.Routine(0, MotionRoutineBuilder.Link(0x03, "wof1", 0))), R("wof1", MotionRoutineBuilder.Routine(0, ShowHide(1, true))) };
            Assert.Equal(0b110, EntityModelLoader.HiddenWeaponSlotsAfterInit(1 << 2, hidesItself, raceBase));

            var showsRanged = new[] { R("init", MotionRoutineBuilder.Routine(0, MotionRoutineBuilder.Link(0x03, "hwso", 0))) };
            Assert.Equal(0b011, EntityModelLoader.HiddenWeaponSlotsAfterInit(1 << 2, showsRanged, raceBase));

            var noInit = new[] { R("lop1", MotionRoutineBuilder.Routine(0)) };
            Assert.Equal(1 << 2, EntityModelLoader.HiddenWeaponSlotsAfterInit(1 << 2, noInit, raceBase));
        }

        private static EntityModel Model(int rangeType)
        {
            var model = new EntityModel { Name = "Test", RangedType = rangeType, DefaultHiddenWeaponSlots = 1 << 2 };
            foreach (var (name, seconds) in new[] { ("idl", 1f), ("btl", 1f), ("yu0", 1f), ("yu1", 1.4f), ("yu2", 1.4f) })
            {
                model.Animations[name] = new AnimationClip { Name = name, KeyFrameDuration = 1f, NumFrames = (int)(seconds * 30f) + 1 };
            }
            foreach (var (name, raw) in RangedRoutines()) model.RawMotionRoutines[name] = raw;
            model.RebuildMotionRoutines();
            return model;
        }

        private static ActionRequest Request(string routine) => new()
        {
            Motion = ActionMotion.Routine,
            Routine = routine,
            Hits = [],
            ReceivedTimestamp = Stopwatch.GetTimestamp()
        };

        [Fact]
        public void AnimationState_ShowsTheRangedWeaponForTheShot_AndHidesItAfter()
        {
            var model = Model(6);
            var state = new EntityAnimationState();
            state.Advance(0f, AnimationCategory.Combat, 0, model);
            Assert.Equal(1 << 2, state.HiddenWeaponSlots); // stowed

            state.EnqueueAction(Request("calg"));
            state.Advance(Tick, AnimationCategory.Combat, 0, model);
            Assert.Equal("yu0", state.CurrentClip!.Name);
            Assert.Equal(0b011, state.HiddenWeaponSlots); // bow out, sword and shield away

            state.EnqueueAction(Request("shlg")); // replaces the held aim
            for (int i = 0; i < 10; i++) state.Advance(Tick, AnimationCategory.Combat, 0, model);
            Assert.Equal("yu2", state.CurrentClip!.Name);
            Assert.Equal(0b011, state.HiddenWeaponSlots);

            for (int i = 0; i < 120; i++) state.Advance(Tick, AnimationCategory.Combat, 0, model);
            Assert.False(state.IsPlayingAction);
            Assert.Equal(1 << 2, state.HiddenWeaponSlots);
        }

        // ---- Retail data (skipped without the game install) ----

        private static ResourceManager? Retail()
        {
            RetailData.SkipIfMissing();
            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();
            return rm;
        }

        /// <summary>The shared weapon routines GordianXI keeps in code are the ones the retail <c>ROM/0/0.DAT</c> carries.</summary>
        [Fact]
        public void SharedWeaponRoutines_MatchTheRetailDat()
        {
            var rm = Retail();
            if (rm == null) return;
            var raw = EntityModelLoader.ParseDatContainer(rm.LoadDatBytes(Path.Combine("ROM", "0", "0.DAT"))!, "shared").Routines!;
            foreach (var (name, expected) in SharedWeaponRoutines.ByName)
            {
                var routine = raw.Single(r => r.Name == name);
                var ops = routine.Commands.Where(c => c.Op == 0x75).Select(c => (c.WeaponSlot, c.HideWeapon)).ToArray();
                Assert.Equal(expected, ops);
            }
        }

        private static EntityModel HumeMale(ResourceManager rm, ushort ranged)
        {
            var grap = new ushort[9];
            grap[8] = ranged;
            return EntityModelLoader.AssembleCharacter(CharacterRace.HumeMale, 1, grap, rm.LoadDatBytes, rm.LoadDatBytesByFileId)!;
        }

        /// <summary>The skinned centre of the model's ranged weapon meshes in a pose, and whether any of it has size.</summary>
        private static (Vector3 Centre, float Extent) RangedWeaponAt(ResourceManager rm, SkeletonPoseEvaluator.EvaluatedPose pose, int fileId)
        {
            var meshes = EntityModelLoader.ParseDatContainer(rm.LoadDatBytesByFileId(fileId)!, "ranged").Meshes;
            Vector3 min = new(float.MaxValue), max = new(float.MinValue), sum = Vector3.Zero;
            int n = 0;
            foreach (var v in meshes.SelectMany(m => m.Vertices))
            {
                var (p, _) = SkeletonPoseEvaluator.SkinVertex(v, pose);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
                sum += p;
                n++;
            }
            return (sum / n, (max - min).Length());
        }

        /// <summary>
        /// Hume male with a bow (ranged model 31, RangeType 6): the bow is in the model as slot 2, hidden by default; a ranged
        /// attack plays <c>lc06</c> / <c>ls06</c> (yu0-yu2), whose clips put the bow's mount bone (joint 89) in the left hand
        /// (joint 85, reference 126) at full size, while the stance holds it at scale 0.
        /// </summary>
        [Fact]
        public void HumeMaleBow_IsHiddenUntilTheShot_AndTheShotPutsItInTheLeftHand()
        {
            var rm = Retail();
            if (rm == null) return;
            var model = HumeMale(rm, 31);
            Assert.Equal(6, model.RangedType);
            Assert.True(EntityModel.IsWeaponSlotHidden(model.DefaultHiddenWeaponSlots, 2));
            Assert.Contains(model.AnimatedMeshGroups, g => g.WeaponSlot == 2);

            var calg = model.MotionRoutines["calg"];
            Assert.Equal(["yu0", "yu1"], calg.Segments.Select(s => s.ClipName));
            Assert.Contains(new WeaponVisibilityChange(0, 2, false), calg.WeaponChanges);
            var shlg = model.MotionRoutines["shlg"];
            Assert.Equal(["yu2"], shlg.Segments.Select(s => s.ClipName));
            Assert.Equal([30], shlg.HitTicks);

            Assert.True(CharacterEquipmentResolver.TryResolveGearFileId(CharacterRace.HumeMale, CharacterSlot.Ranged, 31, out int bowFile));
            var skeleton = model.Skeleton!;
            int leftHand = skeleton.References[126].Index;

            var aim = SkeletonPoseEvaluator.EvaluatePose(skeleton, model.Animations["yu1"], 0.5f, true);
            var (centre, extent) = RangedWeaponAt(rm, aim, bowFile);
            Assert.True(extent > 0.5f, $"the drawn bow spans {extent}");
            Assert.True(Vector3.Distance(aim.Translations[89], aim.Translations[leftHand]) < 0.02f, "mount bone on the left hand");
            Assert.True(Vector3.Distance(centre, aim.Translations[leftHand]) < 0.6f, $"bow centre {centre} vs left hand {aim.Translations[leftHand]}");

            var idle = SkeletonPoseEvaluator.EvaluatePose(skeleton, model.Animations["idl"], 0.5f, true);
            Assert.True(RangedWeaponAt(rm, idle, bowFile).Extent < 0.01f, "the stance holds the bow at scale 0");
        }

        /// <summary>
        /// Death Penalty (ranged model 95) with Tauret in the off hand (sub model 847, whose DAT has an <c>init</c> of its own)
        /// keeps the gun hidden while stowed (#1341): Tauret's <c>init</c> replaced the race's, and the engaged stance drew the
        /// gun on the ground between the legs. The main Rostam (814) has no <c>init</c>.
        /// </summary>
        [Fact]
        public void HumeMaleGunWithTauret_StaysHiddenWhileStowed()
        {
            var rm = Retail();
            if (rm == null) return;
            var grap = new ushort[9];
            grap[6] = 814;
            grap[7] = 847;
            grap[8] = 95;
            var model = EntityModelLoader.AssembleCharacter(CharacterRace.HumeMale, 1, grap, rm.LoadDatBytes, rm.LoadDatBytesByFileId)!;
            Assert.Contains(model.AnimatedMeshGroups, g => g.WeaponSlot == 2);
            Assert.True(EntityModel.IsWeaponSlotHidden(model.DefaultHiddenWeaponSlots, 2));
            Assert.False(EntityModel.IsWeaponSlotHidden(model.DefaultHiddenWeaponSlots, 0));
            Assert.False(EntityModel.IsWeaponSlotHidden(model.DefaultHiddenWeaponSlots, 1));
        }

        /// <summary>A gun (RangeType 3) goes to the right hand (joint 68, reference 127) in <c>gu1</c>.</summary>
        [Fact]
        public void HumeMaleGun_GoesToTheRightHand()
        {
            var rm = Retail();
            if (rm == null) return;
            var model = HumeMale(rm, 57);
            Assert.Equal(3, model.RangedType);
            Assert.Equal(["gu0", "gu1"], model.MotionRoutines["calg"].Segments.Select(s => s.ClipName));
            var aim = SkeletonPoseEvaluator.EvaluatePose(model.Skeleton!, model.Animations["gu1"], 0.5f, true);
            Assert.True(Vector3.Distance(aim.Translations[89], aim.Translations[model.Skeleton!.References[127].Index]) < 0.02f);
        }

        /// <summary>Info byte 14 is the RangeType: flutes 1, harps 2, guns 3, bows 6, handbells 11, stubs none.</summary>
        [Theory]
        [InlineData(64, 1)]
        [InlineData(72, 2)]
        [InlineData(57, 3)]
        [InlineData(24, 4)]
        [InlineData(29, 5)]
        [InlineData(31, 6)]
        [InlineData(113, 11)]
        [InlineData(1, -1)]
        public void RangedType_IsInfoByte14(ushort modelId, int expected)
        {
            var rm = Retail();
            if (rm == null) return;
            Assert.True(CharacterEquipmentResolver.TryResolveGearFileId(CharacterRace.HumeMale, CharacterSlot.Ranged, modelId, out int file));
            Assert.Equal(expected, EntityModelLoader.ReadRangedType(rm.LoadDatBytesByFileId(file)!));
        }
    }
}
