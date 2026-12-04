// tests/Gordian.Core.Tests/Audio/SharedRoutineSoundsTests.cs
using System;
using System.Collections.Generic;
using System.Linq;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Core.Resources.Tables;
using Xunit;

namespace Gordian.Core.Tests.Audio
{
    /// <summary>The sounds of the shared <c>ROM/0/0</c> routines that chants and releases link (#804).</summary>
    public class SharedRoutineSoundsTests
    {
        private static string GameDirectory => RetailData.GameDirectory ?? string.Empty;
        private readonly ITestOutputHelper _output;

        public SharedRoutineSoundsTests(ITestOutputHelper output) => _output = output;

        private static SceneCommand Command(SceneCommandKind kind, byte op, int start, string reference) =>
            new(op, kind, start, 0, reference, 0);

        /// <summary>A small shared file: a chant circle, its release flash, a flash with a sound command, a parent routine.</summary>
        private static EventSceneResource SharedFile()
        {
            var file = EventSceneResource.Parse(ReadOnlySpan<byte>.Empty);
            file.AddRoutine(new SceneRoutine
            {
                Name = "ner2",
                TotalFrames = 1800,
                Commands = new[]
                {
                    Command(SceneCommandKind.SpawnGenerator, 0x02, 0, "gn2s"),
                    Command(SceneCommandKind.SpawnGenerator, 0x02, 0, "gn20"),
                },
            });
            file.AddRoutine(new SceneRoutine { Name = "eis4", TotalFrames = 110, Commands = new[] { Command(SceneCommandKind.SpawnGenerator, 0x02, 0, "ge4s") } });
            file.AddRoutine(new SceneRoutine { Name = "shao", TotalFrames = 150, Commands = new[] { Command(SceneCommandKind.Sound, 0x0A, 0, "5051") } });
            file.AddRoutine(new SceneRoutine { Name = "pare", TotalFrames = 20, Commands = new[] { Command(SceneCommandKind.StartRoutine, 0x03, 12, "eis4") } });
            file.AddGeneratorSound("gn2s", new SceneSoundGenerator(5032, 0, 0));
            file.AddGeneratorSound("ge4s", new SceneSoundGenerator(5017, 0, 0));
            file.AddSound("5051", 5051);
            return file;
        }

        [Fact]
        public void SustainedRoutine_HoldsItsSound_AndAShortOneDoesNot()
        {
            var sounds = new SharedRoutineSounds(SharedFile());
            var chant = Assert.Single(sounds.Of("ner2"));
            Assert.Equal((0, 5032, true), (chant.Tick, chant.Choices[0], chant.Held));
            var flash = Assert.Single(sounds.Of("eis4"));
            Assert.Equal((5017, false), (flash.Choices[0], flash.Held));
        }

        [Fact]
        public void StartedRoutines_AddTheirSoundsAtTheirStart()
        {
            var cue = Assert.Single(new SharedRoutineSounds(SharedFile()).Of("pare"));
            Assert.Equal((12, 5017), (cue.Tick, cue.Choices[0]));
        }

        /// <summary>A shared routine's sound commands count; a presentation's come through its motion routines instead.</summary>
        [Fact]
        public void SoundCommands_CountOnlyWhenAsked()
        {
            var file = SharedFile();
            var cue = Assert.Single(new SharedRoutineSounds(file).Of("shao"));
            Assert.Equal((0x0A, 5051), (cue.Op, cue.Choices[0]));
            Assert.Empty(RoutineSoundCollector.CollectScene(file, "shao", commands: false));
            Assert.Empty(RoutineSoundCollector.CollectScene(file, "none", commands: true));
        }

        /// <summary>A shared routine's viewer variants of one target sound (0x0B, 0x4A, 0x53 at one tick) play once.</summary>
        [Fact]
        public void TargetSoundVariants_PlayOnce()
        {
            var file = SharedFile();
            file.AddRoutine(new SceneRoutine
            {
                Name = "hitv",
                TotalFrames = 40,
                Commands = new[] { Command(SceneCommandKind.Sound, 0x53, 2, "5051"), Command(SceneCommandKind.Sound, 0x0B, 2, "5051") },
            });
            Assert.Single(new SharedRoutineSounds(file).Of("hitv"));
        }

        [Fact]
        public void AddSharedSounds_PlacesThemAtTheirCueTicks_AfterTheRoutinesOwn()
        {
            var shared = new SharedRoutineSounds(SharedFile());
            var own = new[] { new RoutineSoundCue(5, new[] { 6000 }, 0x0A), new RoutineSoundCue(40, new[] { 6001 }, 0x0A) };
            var effects = new[] { new RoutineEffectCue(5, "eis4"), new RoutineEffectCue(0, "ner2") };
            var all = RoutineSoundCollector.AddSharedSounds(own, effects, shared.Of);
            Assert.Equal(new[] { (0, 5032), (5, 6000), (5, 5017), (40, 6001) }, all.Select(c => (c.Tick, c.Choices[0])));
        }

        /// <summary>Model routines and spell effects are not shared routines; with nothing to add the list is the same one.</summary>
        [Fact]
        public void AddSharedSounds_IgnoresModelRoutinesAndSpellEffects()
        {
            var shared = new SharedRoutineSounds(SharedFile());
            var own = new[] { new RoutineSoundCue(0, new[] { 6000 }, 0x0A) };
            var effects = new[] { new RoutineEffectCue(0, "ner2", IsModelRoutine: true), new RoutineEffectCue(0, string.Empty, 921), new RoutineEffectCue(0, "stwh") };
            Assert.Same(own, RoutineSoundCollector.AddSharedSounds(own, effects, shared.Of));
        }

        /// <summary>
        /// Retail (Hume male base motion and <c>ROM/0/0</c>, 2026-12-04): each chant's circle holds its sound through the cast,
        /// each release's flash plays its own; the song chant <c>caso</c> has none.
        /// </summary>
        [Theory]
        [InlineData("cawh", 5032, true)]
        [InlineData("cabk", 5015, true)]
        [InlineData("casm", 5037, true)]
        [InlineData("canj", 5036, true)]
        [InlineData("cabl", 5050, true)]
        [InlineData("cafa", 5061, true)]
        [InlineData("lc10", 5053, true)]
        [InlineData("lc11", 5055, true)]
        [InlineData("shwh", 5017, false)]
        [InlineData("shbk", 5009, false)]
        [InlineData("shsm", 5016, false)]
        [InlineData("shnj", 5035, false)]
        [InlineData("shbl", 5051, false)]
        [InlineData("shfa", 5062, false)]
        [InlineData("shso", 5038, false)]
        [InlineData("ls10", 5054, false)]
        [InlineData("ls11", 5056, false)]
        public void Retail_ChantsAndReleases_PlayTheirSharedRoutinesSounds(string routine, int sound, bool held)
        {
            var cue = Assert.Single(RetailSounds(routine), c => c.Choices.Contains(sound));
            Assert.Equal(held, cue.Held);
        }

        /// <summary>A player's song chant has no chant sound: its notes <c>ner5</c> carry none, and the face's <c>vsng</c> is empty.</summary>
        [Fact]
        public void Retail_SongChant_HasNoSound() => Assert.Empty(RetailSounds("caso"));

        /// <summary>A presentation's own long routines are not held: only the shared routines' are (#804).</summary>
        [Fact]
        public void PresentationRoutines_AreNotHeld()
        {
            var file = SharedFile();
            Assert.False(Assert.Single(RoutineSoundCollector.CollectScene(file, "ner2", commands: false)).Held);
        }

        private IReadOnlyList<RoutineSoundCue> RetailSounds(string routine)
        {
            RetailData.SkipIfMissing();
            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();
            var model = EntityModelLoader.AssembleCharacter(CharacterRace.HumeMale, 1, new ushort[9], rm.LoadDatBytes, rm.LoadDatBytesByFileId)!;
            var all = RoutineSoundCollector.AddSharedSounds(model.GetRoutineSounds(routine), model.GetRoutineEffects(routine), rm.GetSharedRoutineSounds()!.Of);
            _output.WriteLine($"{routine}: {string.Join(", ", all.Select(c => $"{c.Tick}:{string.Join("/", c.Choices)}{(c.Held ? " held" : "")}"))}");
            return all;
        }
    }
}
