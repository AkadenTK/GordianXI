// tests/Gordian.Engine.Tests/Graphics/SceneEffectTargetPassTests.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Gordian.Core.Animation;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Tables;
using Gordian.Core.World;
using Gordian.Engine.Graphics;
using Gordian.Tests.Shared;
using Xunit;

namespace Gordian.Engine.Tests.Graphics
{
    /// <summary>
    /// An action presentation's per-target block (ops 0x31 / 0x32) plays its effects once for each target of the action, in
    /// the S2C 0x028's target order, each pass the block's length after the one before (#773): the scene player runs the
    /// first target's pass and hands over the others, the action's effect player runs each on a follower bound to its
    /// target, and the tracker sends each pass's shared routines to its target. Synthetic DATs, no game data.
    /// </summary>
    public class SceneEffectTargetPassTests
    {
        private const float Tick = 1f / 60f;

        private static readonly ZoneParticleFrame Frame = new(Vector3.Zero, 0.5f, Vector3.One, Vector3.UnitZ);

        /// <summary>
        /// A scene file whose <c>main</c> opens the block at frame 0, starts <c>tgt0</c> in it at 2 and closes it at 10 (a
        /// 10-frame step), then links <c>post</c> at once. <c>tgt0</c> links <c>mark</c> at its frame 0 and, in a block of its
        /// own, <c>in</c> at its frame 2. The links are waiting ones (0x3C), so each run reports itself through
        /// <see cref="SceneEffectPlayer.ActorRoutineFrames"/>.
        /// </summary>
        private static EventSceneResource Scene() => EventSceneResource.Parse(PresentationDatBuilder.Dat(
            PresentationDatBuilder.Routine("main", 200,
                MotionRoutineBuilder.Command(0x31, 2, 2, 0),
                MotionRoutineBuilder.Link(0x03, "tgt0", 8),
                MotionRoutineBuilder.Command(0x32, 2, 0, 0),
                MotionRoutineBuilder.Link(0x3C, "post", 0)),
            PresentationDatBuilder.Routine("tgt0", 100,
                MotionRoutineBuilder.Link(0x3C, "mark", 1),
                MotionRoutineBuilder.Command(0x31, 2, 1, 0),
                MotionRoutineBuilder.Link(0x3C, "in", 4),
                MotionRoutineBuilder.Command(0x32, 2, 0, 0))));

        private static ActorEffectSet None() =>
            new(Array.Empty<WeatherSkyLayer>(), Array.Empty<WeatherRoutineVariant>(), new Dictionary<string, DecodedTexture>());

        /// <summary>What a player runs, frame by frame: its waiting links, and the passes it hands over.</summary>
        private sealed class Recorder
        {
            public readonly SceneEffectPlayer Player;
            public readonly List<(string Link, int Frame)> Links = new();
            public readonly List<(string Command, int Pass, int Frame)> Passes = new();
            public int Frame;

            public Recorder(int targets)
            {
                Player = new SceneEffectPlayer(Scene(), None())
                {
                    TargetCount = targets,
                    ActorRoutineFrames = name => { Links.Add((name, Frame)); return 0; },
                    TargetPassDue = (command, pass) => Passes.Add((command.Reference, pass, Frame)),
                };
                Assert.True(Player.Start(0, "main"));
            }

            public void Run(int frames)
            {
                for (int i = 0; i < frames; i++)
                {
                    Frame++;
                    Player.Advance(1f);
                }
            }
        }

        /// <summary>
        /// A stop after the block (op 0x5F on <c>tgt0</c>) is handed to the further targets' passes too, as what the block
        /// started runs on their players; a single target, or a stop inside the block, hands over nothing.
        /// </summary>
        [Theory]
        [InlineData(3, 1)]
        [InlineData(1, 0)]
        public void StopAfterTheBlock_GoesToTheOtherPasses(int targets, int handed)
        {
            var scene = EventSceneResource.Parse(PresentationDatBuilder.Dat(
                PresentationDatBuilder.Routine("main", 200,
                    MotionRoutineBuilder.Command(0x31, 2, 2, 0),
                    MotionRoutineBuilder.Link(0x03, "tgt0", 8),
                    MotionRoutineBuilder.Command(0x32, 2, 20, 0),
                    MotionRoutineBuilder.Command(0x5F, 4, 0, 0, "tgt0")),
                PresentationDatBuilder.Routine("tgt0", 100, MotionRoutineBuilder.Command(0x5F, 4, 0, 0, "none"))));
            var stops = new List<string>();
            var player = new SceneEffectPlayer(scene, None()) { TargetCount = targets, PassesCommand = c => stops.Add(c.Reference) };
            Assert.True(player.Start(0, "main"));

            for (int i = 0; i < 40; i++) player.Advance(1f);

            Assert.Equal(Enumerable.Repeat("tgt0", handed), stops);
        }

        [Fact]
        public void Decode_GivesOnlyTheBlocksCommandsTheStep()
        {
            var main = Scene().Routines["main"];

            Assert.Equal(10, Assert.Single(main.Commands, c => c.Reference == "tgt0").TargetStepTicks);
            Assert.Equal(0, Assert.Single(main.Commands, c => c.Reference == "post").TargetStepTicks);
        }

        [Fact]
        public void Block_RunsTheFirstPassAtOnce_AndHandsOverTheOthersOneStepApart()
        {
            var recorder = new Recorder(targets: 3);

            recorder.Run(40);

            Assert.Equal(new[] { ("tgt0", 1, 12), ("tgt0", 2, 22) }, recorder.Passes);
            Assert.Contains(("mark", 2), recorder.Links);
            Assert.Single(recorder.Links, l => l.Link == "mark");
        }

        [Fact]
        public void CommandsAfterTheBlock_KeepTheirOwnClock()
        {
            var recorder = new Recorder(targets: 4);

            recorder.Run(40);

            Assert.Contains(("post", 10), recorder.Links);
            Assert.Equal(32, recorder.Passes.Max(p => p.Frame));
        }

        [Fact]
        public void OneTarget_HandsOverNothing()
        {
            var recorder = new Recorder(targets: 1);

            recorder.Run(40);

            Assert.Empty(recorder.Passes);
            Assert.Equal(new[] { ("mark", 2), ("in", 3), ("post", 10) }, recorder.Links);
            Assert.True(recorder.Player.IsIdle);
        }

        [Fact]
        public void RoutineStartedInsideAPass_DoesNotRunItsOwnBlockPerTargetAgain()
        {
            var recorder = new Recorder(targets: 3);

            recorder.Run(40);

            // tgt0's own block (in) runs once, for the first target, and is not handed over.
            Assert.Single(recorder.Links, l => l.Link == "in");
            Assert.All(recorder.Passes, p => Assert.Equal("tgt0", p.Command));
        }

        [Fact]
        public void PendingPasses_KeepThePlayerBusy_AfterItsRoutinesEnd()
        {
            var recorder = new Recorder(targets: 3);

            recorder.Run(11);
            Assert.Equal(0, recorder.Player.RunningCount);
            Assert.Equal(2, recorder.Player.PendingPassCount);
            Assert.False(recorder.Player.IsIdle);

            recorder.Run(11);
            Assert.Equal(0, recorder.Player.PendingPassCount);
            Assert.True(recorder.Player.IsIdle);
        }

        [Fact]
        public void APassAlreadyDue_IsHandedOverInTheSameFrame()
        {
            var recorder = new Recorder(targets: 3);

            recorder.Frame = 1;
            recorder.Player.Advance(15f);

            // tgt0 ran at frame 2, 13 frames before the clock: pass 1 (due at 12) comes now, pass 2 (due at 22) later.
            Assert.Equal(new[] { ("tgt0", 1, 1) }, recorder.Passes);
            Assert.Equal(1, recorder.Player.PendingPassCount);
        }

        [Fact]
        public void Run_PlaysOnePassForItsTargetOnly()
        {
            var resource = Scene();
            var command = Assert.Single(resource.Routines["main"].Commands, c => c.Reference == "tgt0");
            var links = new List<string>();
            var passes = 0;
            var follower = new SceneEffectPlayer(resource, None())
            {
                TargetCount = 3,
                ActorRoutineFrames = name => { links.Add(name); return 0; },
                TargetPassDue = (_, _) => passes++,
            };

            follower.Run(command);
            for (int i = 0; i < 20; i++) follower.Advance(1f);

            Assert.Equal(new[] { "mark", "in" }, links);
            Assert.Equal(0, passes);
        }

        // --- The action's players and the tracker -------------------------------------------------------------------

        /// <summary>
        /// A synthetic Curaga (spell 7, file 2807), as the Core target-pass tests author it: <c>main</c> waits on the release
        /// (0x3C <c>shwh</c>), opens the block at tick 4, starts <c>tgt0</c> in it at 5 and closes it at 14 (a 10-tick step).
        /// <c>tgt0</c> starts the shared <c>eis9</c> at once and shows the result (<c>mdam</c>) 5 ticks later.
        /// </summary>
        private static ActionAsset Curaga()
        {
            byte[] dat = PresentationDatBuilder.Dat(
                PresentationDatBuilder.Routine("main", 200,
                    MotionRoutineBuilder.Link(0x3C, "shwh", 4),
                    MotionRoutineBuilder.Command(0x31, 2, 1, 0),
                    MotionRoutineBuilder.Link(0x03, "tgt0", 9),
                    MotionRoutineBuilder.Command(0x32, 2, 0, 0)),
                PresentationDatBuilder.Routine("tgt0", 40,
                    MotionRoutineBuilder.Link(0x03, "eis9", 5),
                    MotionRoutineBuilder.Link(0x03, "mdam", 0)));
            return new ActionMotionLibrary(id => id == 2807 ? dat : null).Resolve(ActionCategory.MagicFinish, 7, CharacterRace.Unknown)!;
        }

        private static ActionRequest ThreeTargets(ActionAsset spell) => new()
        {
            Motion = ActionMotion.CastRelease,
            Category = ActionCategory.MagicFinish,
            Asset = spell,
            Hits = [new ActionHit(10, default), new ActionHit(11, default), new ActionHit(12, default)],
            ReceivedTimestamp = Stopwatch.GetTimestamp()
        };

        [Fact]
        public void EffectPlayer_RunsEachFurtherTargetsPassOnAFollowerBoundToThatTarget()
        {
            var spell = Curaga();
            var effect = new ActionEffectEvent(ActionEffectEventKind.Presentation, 1, 10, Request: ThreeTargets(spell));
            var player = ActionEffectPlayer.ForAction(spell, None(), effect, _ => null);
            Assert.True(player.Start());
            Assert.Equal(3, player.TargetCount);

            var followers = new List<(ActionEffectPlayer Player, int Frame)>();
            var taken = new List<ActionEffectPlayer>();
            for (int frame = 1; frame <= 40; frame++)
            {
                player.Update(1f, Frame, Frame, Frame);
                taken.Clear();
                player.TakeTargetPasses(taken);
                foreach (var follower in taken) followers.Add((follower, frame));
            }

            // Routine frames 15 and 25 on the several-target clock (#773: 0.72 of each frame).
            Assert.Equal(new[] { (11u, 1, 11), (12u, 2, 18) }, followers.Select(f => (f.Player.TargetId, f.Player.TargetPass, f.Frame)));
            Assert.All(followers, f =>
            {
                Assert.Equal(1u, f.Player.ActorId);
                Assert.Same(spell, f.Player.Asset);
                Assert.Equal(1, f.Player.TargetCount);
                Assert.Null(f.Player.Player.ActorRoutineFrames);
                Assert.Equal(player.ClockSpeed, f.Player.ClockSpeed);
            });
            Assert.Equal(10u, player.TargetId);
            Assert.Equal(0, player.TargetPass);
        }

        [Fact]
        public void EffectPlayer_ForOneTarget_MakesNoFollower()
        {
            var spell = Curaga();
            var request = new ActionRequest { Asset = spell, Hits = [new ActionHit(10, default)] };
            var player = ActionEffectPlayer.ForAction(spell, None(), new ActionEffectEvent(ActionEffectEventKind.Presentation, 1, 10, Request: request), _ => null);
            Assert.True(player.Start());

            var taken = new List<ActionEffectPlayer>();
            for (int frame = 0; frame < 40; frame++)
            {
                player.Update(1f, Frame, Frame, Frame);
                player.TakeTargetPasses(taken);
            }

            Assert.Empty(taken);
            Assert.Equal(1, player.TargetCount);
        }

        [Fact]
        public void Tracker_SendsEachPassesSharedRoutineToItsTarget()
        {
            var spell = Curaga();
            var caster = PresentationDatBuilder.Caster();
            var entity = new WorldEntity(1, 1, EntityType.Player);
            var tracker = new ActionEffectTracker();
            var events = new List<ActionEffectEvent>();
            entity.Animation.Advance(0f, AnimationCategory.Combat, 0, caster);
            tracker.Step(entity, events);
            tracker.EndFrame();
            Assert.Empty(events);

            // eis9 at 71 (the release's 61 + 5 + 5) x 0.72 = 51, then a 7-tick step (#773). Two targets: the tracker follows
            // cues while the body plays (the synthetic release ends at 61), so a third pass at 65 would come after it.
            var two = ThreeTargets(spell);
            entity.Animation.EnqueueAction(new ActionRequest
            {
                Motion = two.Motion, Category = two.Category, Asset = spell, Hits = [two.Hits[0], two.Hits[1]], ReceivedTimestamp = two.ReceivedTimestamp
            });
            for (int frame = 0; frame < 90; frame++)
            {
                entity.Animation.Advance(Tick, AnimationCategory.Combat, 0, caster);
                tracker.Step(entity, events);
                tracker.EndFrame();
            }

            Assert.Equal(10u, Assert.Single(events, e => e.Kind == ActionEffectEventKind.Presentation).TargetId);
            Assert.Equal(new[] { 10u, 11u },
                events.Where(e => e.Kind == ActionEffectEventKind.SharedRoutine && e.Routine == "eis9").Select(e => e.TargetId));
        }
    }
}
