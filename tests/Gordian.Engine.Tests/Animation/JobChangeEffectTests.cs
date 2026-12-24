// tests/Gordian.Engine.Tests/Animation/JobChangeEffectTests.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Gordian.Core.Animation;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Containers;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Core.Resources.Ui;
using Gordian.Core.World;
using Gordian.Engine.Animation;
using Gordian.Engine.Sessions;
using Gordian.Engine.Ui;
using Gordian.Engine.Tests.Ui;
using Gordian.Engine.Tests.Resources;
using Xunit;

namespace Gordian.Engine.Tests.Animation
{
    /// <summary>The job change effect (#1481): the old look until the effect lets go of it, and the moogle's spin.</summary>
    public class JobChangeEffectTests
    {
        private const uint Me = 0x01000001, MoogleId = 0x010EA05A;

        private static SceneRoutine Routine(int total, params byte[][] commands) =>
            SceneRoutine.Decode(EffectRoutineBuilder.BuildPayload(total, commands.ToList()), "main")!;

        /// <summary>File 5038's colour commands: out over 145-210, a 250-tick hold, back in over 287-313.</summary>
        private static SceneRoutine JobChange() => Routine(313, Commands);

        private static byte[][] Commands => new[]
        {
            MotionRoutineBuilder.Command(0x2E, 2, 0, 250), EffectRoutineBuilder.Command(0x02, 145, 0, "g004"),
            EffectRoutineBuilder.ColorCommand(0x29, 142, 65, 0x00808080), EffectRoutineBuilder.ColorCommand(0x29, 26, 26, 0x80808080),
        };

        /// <summary>An effect file with those commands alone, as file 5038.</summary>
        private static ActionMotionLibrary Library() => new(id => id == LevelChangeEffectController.JobChangeFileId
            ? PresentationDatBuilder.Section("main", DatSectionType.EffectRoutine, EffectRoutineBuilder.BuildPayload(313, Commands.ToList())) : null);

        [Fact]
        public void AFadeAfterTheHold_StillPlays_AndOnlyThenIsTheColourDropped()
        {
            var track = new ActorColorTrack();
            track.Schedule(JobChange(), 0.0);

            Assert.Equal(1f, track.Sample(144 / 60.0).W, 3);
            Assert.Equal(0.5f, track.Sample(177.5 / 60.0).W, 2);
            Assert.Equal(0f, track.Sample(211 / 60.0).W, 3);
            Assert.Equal(0f, track.Sample(251 / 60.0).W, 3); // past the hold: still out
            Assert.Equal(0f, track.Sample(286 / 60.0).W, 3);
            Assert.Equal(0.5f, track.Sample(300 / 60.0).W, 2);
            Assert.Equal(ActorColorTrack.AsDrawn, track.Sample(314 / 60.0));
            Assert.False(track.IsActive);
        }

        /// <summary>A second change 4 s after the first (retail on local LSB, 2026-12-24): the first still brings the body back, then the second takes it out.</summary>
        [Fact]
        public void ASecondChangeWhileHidden_PlaysBothFades()
        {
            var track = new ActorColorTrack();
            track.Schedule(JobChange(), 0.0);
            track.Schedule(JobChange(), 4.0);

            Assert.Equal(0f, track.Sample(4.5).W, 3);
            Assert.Equal(1f, track.Sample(5.3).W, 3);
            Assert.Equal(0f, track.Sample(8.0).W, 3);
            Assert.Equal(1f, track.Sample(9.3).W, 3);
        }

        [Fact]
        public void TheOldLook_IsDrawnUntilTheEffectLetsGoOfIt()
        {
            var entity = new PlayerEntity(Me, 5);
            entity.Appearance.CopyFrom(new ushort[] { 0x0101, 0x1040 });
            var old = entity.Appearance.Copy();
            entity.Appearance.CopyFrom(new ushort[] { 0x0101, 0x1000 });
            Assert.Equal(0x1000, entity.DrawnAppearance.Head);
            Assert.False(entity.IsChangingJob);

            double now = SceneClock.Seconds;
            entity.JobChange = new JobChangeFade(old, now + 1000, now + 2000);
            Assert.Equal((0x1040, true), (entity.DrawnAppearance.Head, entity.IsChangingJob));

            entity.JobChange = new JobChangeFade(old, now - 1, now + 1000); // let go: the new look comes back
            Assert.Equal((0x1000, true), (entity.DrawnAppearance.Head, entity.IsChangingJob));

            entity.JobChange = new JobChangeFade(old, now - 2, now - 1); // over, with nothing to end it
            Assert.Equal((0x1000, false), (entity.DrawnAppearance.Head, entity.IsChangingJob));
        }

        [Fact]
        public void AnEventsLook_WinsOverTheHeldOne()
        {
            var entity = new PlayerEntity(Me, 5) { EventAppearance = new EntityAppearance { ModelId = 7 } };
            entity.JobChange = new JobChangeFade(new EntityAppearance(), SceneClock.Seconds + 1000, SceneClock.Seconds + 2000);
            Assert.Equal(7u, entity.DrawnAppearance.ModelId);
        }

        [Fact]
        public void AMissingEffectFile_HoldsNoLook()
        {
            var (world, me) = World();
            var controller = new LevelChangeEffectController { Library = new ActionMotionLibrary(_ => null) };
            controller.Attach(new CombatState(), world);
            controller.PlayJobChange(me);
            Assert.Null(me.JobChange);
        }

        /// <summary>
        /// The effect holds the look the character has as it starts, to the end of the file's 0x2E. A second change before that
        /// carries the same look on, so the body comes back between the two in the gear from before both (retail on local LSB,
        /// 2026-12-24); one after it holds the first change's.
        /// </summary>
        [Fact]
        public void PlayJobChange_HoldsTheLook_AndASecondOneInTimeCarriesItOn()
        {
            var (world, me) = World();
            me.Appearance.CopyFrom(new ushort[] { 0x0101, 0x1040 });
            var controller = new LevelChangeEffectController { Library = Library() };
            controller.Attach(new CombatState(), world);

            controller.PlayJobChange(me);
            me.Appearance.CopyFrom(new ushort[] { 0x0101, 0x1000 }); // S2C 0x051, after the 0x01B
            Assert.Equal((0x1040, true), (me.DrawnAppearance.Head, me.ActorColor.IsActive));
            Assert.Equal((313 - 250) / 60.0, me.JobChange!.EndsAt - me.JobChange.LookUntil, 3);

            controller.PlayJobChange(me);
            me.Appearance.CopyFrom(new ushort[] { 0x0101, 0x1001 });
            Assert.Equal(0x1040, me.JobChange!.OldLook.Head);

            me.JobChange = me.JobChange with { LookUntil = SceneClock.Seconds - 1 };
            controller.PlayJobChange(me);
            Assert.Equal(0x1001, me.JobChange!.OldLook.Head);
        }

        /// <summary>
        /// The session's part: Change Jobs opening in the Mog House starts the moogle's spin, and the jobs asked for, once S2C
        /// 0x01B brings them, play the effect toward it.
        /// </summary>
        [Fact]
        public void Session_SpinsTheMoogle_AndPlaysTheEffectTowardIt()
        {
            using var session = new CharacterSession("JobChange" + Guid.NewGuid().ToString("N")[..6], 1001, "fixture", new SessionNetworkManager("127.0.0.1", 54230));
            session.LocalPlayer.ServerId = Me;
            session.World.UpsertEntity(new PlayerEntity(Me, 5) { Name = "Me" });
            session.LevelChangeEffects.Library = Library();
            var menus = session.ActionService.Menus;
            menus.Library = UiResourceLibrary.FromDefinitions(new[]
            {
                StockUiJobChangeTests.Menu(StockUiMogHouse.MoogleMenu, 16, 208, 112, 120, 7), StockUiJobChangeTests.Menu(StockUiJobChange.Menu, 16, 256, 112, 40, 2),
            });
            menus.InMogHouse = () => true;
            void OpenChangeJobs()
            {
                menus.CloseAll();
                Assert.True(menus.OpenMoogleMenu());
                menus.Top!.SelectedButtonId = 3;
                menus.Activate();
                Assert.Equal(StockUiJobChange.Menu, menus.Top!.Name);
            }
            OpenChangeJobs(); // no moogle: nothing to spin
            var moogle = Add(session.World, MoogleId, 90, new Vector3(0, 0, 1.5f), "job0");
            OpenChangeJobs();
            Assert.Equal("job0", moogle.Animation.PeekQueuedRoutine());

            var effects = new List<ActorEffectRequest>();
            session.World.TakeActorEffects(session.World.CurrentZoneId, effects);
            effects.Clear();
            var job = new byte[92];
            job[4] = (byte)JobId.WhiteMage;
            session.LocalPlayer.UpdateFromJobInfo(new S2C_0x01B_JobInfo(job)); // not asked for: a login's
            session.World.TakeActorEffects(session.World.CurrentZoneId, effects);
            Assert.Empty(effects);

            _ = menus.JobChangeRequested!(JobId.Warrior, JobId.None);
            job[4] = (byte)JobId.Warrior;
            session.LocalPlayer.UpdateFromJobInfo(new S2C_0x01B_JobInfo(job));
            session.World.TakeActorEffects(session.World.CurrentZoneId, effects);
            var posted = Assert.Single(effects);
            Assert.Equal((Me, MoogleId, LevelChangeEffectController.JobChangeFileId), (posted.ActorServerId, posted.TargetServerId, posted.Asset!.FileId));
        }

        /// <summary>The nearest entity whose model has the spin, whatever else stands closer; none out of range.</summary>
        [Fact]
        public void FindMoogle_TakesTheNearestModelWithTheSpin()
        {
            var (world, me) = World();
            var controller = new LevelChangeEffectController();
            controller.Attach(new CombatState(), world);
            Add(world, 0x010EA001, 1, new Vector3(0.5f, 0, 0), "tlk0");
            Assert.Null(controller.FindMoogle(me));
            Add(world, 0x010EA002, 2, new Vector3(LevelChangeEffectController.MoogleRange + 1, 0, 0), "job0");
            Assert.Null(controller.FindMoogle(me));
            Add(world, 0x010EA003, 3, new Vector3(6, 0, 0), "job0");
            var moogle = Add(world, MoogleId, 90, new Vector3(0, 0, 1.5f), "job0");
            Assert.Same(moogle, controller.FindMoogle(me));
        }

        /// <summary>
        /// The retail file: the character is the effect's actor and the moogle its target (the green swirl and sparkles spawn
        /// there), and the held look follows the file's own fade. Skipped without the game install.
        /// </summary>
        [Fact]
        public void RetailEffect_PlaysTowardTheMoogle_AndHoldsTheLookToItsFadesEnd()
        {
            RetailData.SkipIfMissing();
            var rm = new ResourceManager(RetailData.GameDirectory ?? string.Empty);
            rm.InitializeFileTable();
            var (world, me) = World();
            me.Appearance.CopyFrom(new ushort[] { 0x0101, 0x1040 });
            var moogle = Add(world, MoogleId, 90, new Vector3(0, 0, 1.5f), "job0");
            var controller = new LevelChangeEffectController { Library = new ActionMotionLibrary(rm.LoadDatBytesByFileId) };
            controller.Attach(new CombatState(), world);

            controller.PlayJobChange(me, moogle);
            me.Appearance.CopyFrom(new ushort[] { 0x0101, 0x1000 }); // S2C 0x051, after the 0x01B

            var effects = new List<ActorEffectRequest>();
            world.TakeActorEffects(world.CurrentZoneId, effects);
            var posted = Assert.Single(effects);
            Assert.Equal((Me, MoogleId, LevelChangeEffectController.JobChangeFileId), (posted.ActorServerId, posted.TargetServerId, posted.Asset!.FileId));
            Assert.True(me.ActorColor.IsActive);
            Assert.False(moogle.ActorColor.IsActive);
            Assert.NotNull(me.JobChange);
            Assert.Equal(0x1040, me.JobChange.OldLook.Head);
            Assert.Equal((313 - 250) / 60.0, me.JobChange.EndsAt - me.JobChange.LookUntil, 3);

            var targets = rm.GetSceneEffects(LevelChangeEffectController.JobChangeFileId)!.Layers
                .Where(l => l.Emitter?.Definition.AttachType == ParticleAttachType.TargetActor).Select(l => l.Name).Order();
            Assert.Equal(new[] { "g000", "g001", "g002", "g003" }, targets);
        }

        private static (WorldState World, WorldEntity Me) World()
        {
            var world = new WorldState();
            var me = new PlayerEntity(Me, 5) { Name = "Me" };
            world.UpsertEntity(me);
            return (world, me);
        }

        /// <summary>An NPC whose drawn model has the one routine.</summary>
        private static WorldEntity Add(WorldState world, uint id, ushort index, Vector3 position, string routine)
        {
            var model = new EntityModel { Name = "Npc" };
            model.Animations["jo0"] = new AnimationClip { Name = "jo0", KeyFrameDuration = 1f, NumFrames = 66 };
            model.RawMotionRoutines[routine] = MotionRoutineDecoder.Decode(MotionRoutineBuilder.Routine(216, MotionRoutineBuilder.PlayClip("jo0?", 0, 216, 0, 0, 1)), routine)!;
            model.RebuildMotionRoutines();
            var entity = new WorldEntity(id, index, EntityType.Npc) { Position = position };
            entity.Animation.Advance(0f, AnimationCategory.Idle, 0, model);
            world.UpsertEntity(entity);
            return entity;
        }
    }
}
