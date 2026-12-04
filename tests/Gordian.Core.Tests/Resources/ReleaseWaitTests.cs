// tests/Gordian.Core.Tests/Resources/ReleaseWaitTests.cs
using System;
using System.Collections.Generic;
using System.Linq;
using Gordian.Core.Animation;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Xunit;

namespace Gordian.Core.Tests.Resources
{
    /// <summary>
    /// Blocking links wait for what the linked routine waits for (#804): a spell's <c>main</c> links the caster's release with
    /// 0x3C, and the 1-tick release waits on the shared <c>wash</c> (60 frames), so the spell's own commands start 61 ticks in.
    /// </summary>
    public class ReleaseWaitTests
    {
        private static RawMotionRoutine R(string name, byte[] payload) => MotionRoutineDecoder.Decode(payload, name)!;

        private static Dictionary<string, RawMotionRoutine> Routines() => new()
        {
            ["shwh"] = R("shwh", MotionRoutineBuilder.Routine(1,
                MotionRoutineBuilder.Link(0x03, "eis4", 0), MotionRoutineBuilder.PlayClip("mw1?", 1, 30, 0, 0, 1),
                MotionRoutineBuilder.Link(0x3B, "wash", 0))),
            ["main"] = R("main", MotionRoutineBuilder.Routine(200,
                MotionRoutineBuilder.Link(0x3C, "shwh", 2), MotionRoutineBuilder.Link(0x03, "tgt0", 0))),
            ["tgt0"] = R("tgt0", MotionRoutineBuilder.Routine(239,
                MotionRoutineBuilder.PlayClip("tg0?", 200, 10, 0, 0, 1), MotionRoutineBuilder.Link(0x03, "mdam", 0))),
            ["wait"] = R("wait", MotionRoutineBuilder.Routine(0, MotionRoutineBuilder.Link(0x3B, "l000", 0), MotionRoutineBuilder.Link(0x3B, "l000", 0))),
            ["l000"] = R("l000", MotionRoutineBuilder.Routine(60, MotionRoutineBuilder.PlayClip("g20?", 60, 60, 0, 0, 1))),
        };

        [Fact]
        public void Release_WaitsForItsSharedWash()
        {
            var routines = Routines();
            Assert.Equal(61, MotionRoutineDecoder.WaitTicks(routines["shwh"], routines));
            Assert.Equal(60, MotionRoutineDecoder.LinkWaitTicks("waso", routines));
            Assert.Equal(0, MotionRoutineDecoder.LinkWaitTicks("eis4", routines));
        }

        /// <summary>A routine of length 0 that only chains others waits for all of them in turn (the work schedules, #455).</summary>
        [Fact]
        public void ChainOfLength0_WaitsForEachLink() =>
            Assert.Equal(120, MotionRoutineDecoder.WaitTicks(Routines()["wait"], Routines()));

        /// <summary>
        /// Commands after a direct blocking link to the shared <c>wash</c> wait for it in every walk: the clips, the sounds
        /// and the effect cues (#804, round 3 review).
        /// </summary>
        [Fact]
        public void CommandsAfterASharedWait_StartAfterItInEveryWalk()
        {
            var routines = new Dictionary<string, RawMotionRoutine>
            {
                ["rel2"] = RoutineSoundCollector.ResolveSoundIds(R("rel2", MotionRoutineBuilder.Routine(1,
                    MotionRoutineBuilder.Link(0x3B, "wash", 0), MotionRoutineBuilder.Link(0x03, "eis4", 0),
                    MotionRoutineBuilder.Command(0x0A, 4, 0, 0, "snd0"), MotionRoutineBuilder.PlayClip("mw2?", 30, 30, 0, 0, 1))),
                    new Dictionary<string, int> { ["snd0"] = 5017 }),
            };
            Assert.Equal(new[] { 60 }, MotionRoutineDecoder.Build(routines, "rel2", _ => true)!.Segments.Select(s => s.StartTick));
            Assert.Equal(new[] { 60 }, RoutineSoundCollector.Collect(routines, "rel2").Select(c => c.Tick));
            Assert.Equal(new[] { 60 }, RoutineEffectCollector.Collect(routines, "rel2").Where(c => c.Routine == "eis4").Select(c => c.Tick));
        }

        /// <summary>A routine whose blocking link to another of the actor's routines runs past its own length waits for the link.</summary>
        [Fact]
        public void BlockingLink_PastTheRoutinesLength_ExtendsItsWait()
        {
            var routines = new Dictionary<string, RawMotionRoutine>
            {
                ["shrt"] = R("shrt", MotionRoutineBuilder.Routine(10, MotionRoutineBuilder.Link(0x3B, "l000", 0))),
                ["l000"] = R("l000", MotionRoutineBuilder.Routine(60, MotionRoutineBuilder.PlayClip("g20?", 60, 60, 0, 0, 1))),
            };
            Assert.Equal(60, MotionRoutineDecoder.WaitTicks(routines["shrt"], routines));
        }

        /// <summary>
        /// The effect file's <c>main</c> as it runs on an actor (#804): the commands after the 0x3C link to the release start
        /// 61 ticks later, so the spell's audio generator and particle effects follow the release; the file's own copy stays.
        /// </summary>
        [Fact]
        public void MainOnModel_PlacesTheSpellsOwnCommandsAfterTheRelease()
        {
            var model = new EntityModel { Name = "caster" };
            model.RawMotionRoutines["shwh"] = Routines()["shwh"];
            var bank = new EventMotionBank(2801, Array.Empty<AnimationClip>(),
                [R("main", MotionRoutineBuilder.Routine(200, MotionRoutineBuilder.Link(0x3C, "shwh", 1)))]);
            var effects = EventSceneResource.Parse(ReadOnlySpan<byte>.Empty);
            effects.AddRoutine(new SceneRoutine
            {
                Name = "main",
                TotalFrames = 200,
                Commands = new[]
                {
                    new SceneCommand(0x3C, SceneCommandKind.LinkActorRoutine, 0, 0, "shwh", 0),
                    new SceneCommand(0x02, SceneCommandKind.SpawnGenerator, 1, 0, "gs00", 0),
                },
            });
            effects.AddGeneratorSound("gs00", new SceneSoundGenerator(3032, 0, 0));
            var asset = new ActionAsset(ActionAssetKind.Spell, 144, 2944, bank, effects);

            var main = asset.MainOnModel(model)!;
            Assert.Equal(new[] { 0, 62 }, main.Commands.Select(c => c.StartFrame));
            Assert.Equal(1, effects.Routines["main"].Commands[1].StartFrame);
            Assert.Contains(asset.GetSoundsOnModel(model), c => c.Tick == 62 && c.Choices.Contains(3032) && !c.Held);
            Assert.Equal(new[] { 1 }, asset.GeneratorSounds.Select(c => c.Tick));
        }

        [Fact]
        public void SpellMain_RunsItsOwnCommandsAfterTheRelease()
        {
            var routines = Routines();
            var main = MotionRoutineDecoder.Build(routines, "main", _ => true)!;
            // The release's clip at 0; tgt0, linked at tick 2, after the 61-tick wait: its clip at 63, its hit 200 later.
            Assert.Equal([("mw1", 0), ("tg0", 63)], main.Segments.Select(s => (s.ClipName, s.StartTick)));
            Assert.Equal([263], main.HitTicks);
            Assert.Contains(RoutineEffectCollector.Collect(routines, "main"), c => c.Routine == "eis4" && c.Tick == 0);
        }
    }
}
