// tests/Gordian.Engine.Tests/Graphics/HitSparkTests.cs
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Gordian.Core.Animation;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Core.World;
using Gordian.Engine.Graphics;
using Gordian.Tests.Shared;
using Xunit;

namespace Gordian.Engine.Tests.Graphics
{
    /// <summary>
    /// A hit's sparks (#699): when a reaction lands, the target's reaction routine runs the attacker's hit routine (op 0x09),
    /// whose shared routines are the spark, and the shared hit routines add the critical hit's, additional effect's and
    /// spikes' effects.
    /// </summary>
    public class HitSparkTests
    {
        private const float Tick = 1f / 60f;
        private const uint AttackerId = 7, TargetId = 1;

        private static void Add(EntityModel model, string name, params byte[][] commands) =>
            model.RawMotionRoutines[name] = MotionRoutineDecoder.Decode(MotionRoutineBuilder.Routine(2, commands), name)!;

        /// <summary>A target as retail authors one: <c>damg</c> / <c>gur1</c> / <c>ldam</c> run the attacker's hit routine; <c>gurd</c> runs none.</summary>
        private static EntityModel Target()
        {
            var model = new EntityModel { Name = "target" };
            Add(model, "damg", MotionRoutineBuilder.Link(0x09, "chit", 0), MotionRoutineBuilder.Link(0x57, "sdam", 0));
            Add(model, "gur1", MotionRoutineBuilder.Link(0x09, "chit", 0));
            Add(model, "gurd", MotionRoutineBuilder.Command(0x5A, 2, 0, 0));
            Add(model, "ldam", MotionRoutineBuilder.Link(0x09, "lhit", 0));
            Add(model, "sdam", MotionRoutineBuilder.Command(0x0A, 3, 0, 0, "6005"));
            model.RebuildMotionRoutines();
            return model;
        }

        /// <summary>
        /// An attacker whose hit routines link its weapons' effect routines, as a character's do; <c>chit</c>'s links to
        /// <c>se h</c> (here unresolved) and <c>none</c> name no shared routine, so they start nothing.
        /// </summary>
        private static EntityModel Attacker(bool subWeapon = true)
        {
            var model = new EntityModel { Name = "attacker" };
            model.Animations["bt0"] = new AnimationClip { Name = "bt0", KeyFrameDuration = 1f, NumFrames = 31 };
            model.RawMotionRoutines["bti0"] = MotionRoutineDecoder.Decode(MotionRoutineBuilder.Routine(60, MotionRoutineBuilder.PlayClip("bt0?", 0, 60, 10, 10, 1)), "bti0")!;
            Add(model, "chit", MotionRoutineBuilder.Link(0x57, "se h", 0), MotionRoutineBuilder.Link(0x57, "ef h", 0), MotionRoutineBuilder.Link(0x03, "none", 0));
            Add(model, "ef h", MotionRoutineBuilder.Link(0x03, "hit1", 0));
            if (subWeapon) Add(model, "efhl", MotionRoutineBuilder.Link(0x03, "hitl", 0));
            Add(model, "lhit", MotionRoutineBuilder.Link(0x57, "eflg", 0));
            Add(model, "eflg", MotionRoutineBuilder.Link(0x03, "sho1", 0));
            model.RebuildMotionRoutines();
            return model;
        }

        private sealed class Scene
        {
            public readonly EntityModel TargetModel = Target();
            public readonly EntityModel AttackerModel;
            public readonly WorldEntity TargetEntity = new(TargetId, (ushort)TargetId, EntityType.Monster);
            public readonly WorldEntity AttackerEntity;
            public readonly ActionEffectTracker Tracker = new();
            public SharedHitRoutines? Hits = Shared();

            public Scene(bool subWeapon = true, uint attackerId = AttackerId)
            {
                AttackerModel = Attacker(subWeapon);
                AttackerEntity = new(attackerId, (ushort)attackerId, attackerId < PartyMember.FirstNonPlayerId ? EntityType.Player : EntityType.Monster);
                TargetEntity.Animation.Advance(0f, AnimationCategory.Combat, 0, TargetModel);
                AttackerEntity.Animation.Advance(0f, AnimationCategory.Combat, 0, AttackerModel);
                Assert.Empty(Step());
            }

            public List<ActionEffectEvent> Step()
            {
                var events = new List<ActionEffectEvent>();
                Tracker.Step(TargetEntity, events, id => id == AttackerEntity.ServerId ? AttackerEntity : null, Hits);
                Tracker.EndFrame();
                return events;
            }

            public List<ActionEffectEvent> Land(ActionResolution resolution, ActionCategory category = ActionCategory.BasicAttack, CombatActionResult result = default)
            {
                TargetEntity.Animation.EnqueueReaction(new HitReaction(resolution, 0f, 0, true, default, AttackerEntity.ServerId, 0, 0, Stopwatch.GetTimestamp(),
                    result with { Resolution = resolution }, category));
                TargetEntity.Animation.Advance(Tick, AnimationCategory.Combat, 0, TargetModel);
                return Step();
            }
        }

        private static (ActionEffectEventKind, uint, uint, string)[] Shown(List<ActionEffectEvent> events) =>
            events.Select(e => (e.Kind, e.ActorId, e.TargetId, e.Routine)).ToArray();

        [Fact]
        public void Hit_StartsTheAttackersSpark_OnTheAttackerTowardTheTarget_Once()
        {
            var scene = new Scene();
            Assert.Equal(new[] { (ActionEffectEventKind.SharedRoutine, AttackerId, TargetId, "hit1") }, Shown(scene.Land(ActionResolution.Hit)));
            Assert.Empty(scene.Step());
            Assert.Equal(new[] { (ActionEffectEventKind.SharedRoutine, AttackerId, TargetId, "hit1") }, Shown(scene.Land(ActionResolution.Block)));
        }

        [Theory]
        [InlineData(ActionResolution.Guard)]
        [InlineData(ActionResolution.Parry)]
        [InlineData(ActionResolution.Miss)]
        public void GuardParryAndMiss_ShowNoSpark(ActionResolution resolution) =>
            Assert.Empty(new Scene().Land(resolution));

        [Fact]
        public void SpellResult_ShowsNoSpark() =>
            Assert.Empty(new Scene().Land(ActionResolution.Hit, ActionCategory.MagicFinish));

        [Fact]
        public void RangedHit_StartsTheRangedSpark() =>
            Assert.Equal(new[] { (ActionEffectEventKind.SharedRoutine, AttackerId, TargetId, "sho1") },
                Shown(new Scene().Land(ActionResolution.Hit, ActionCategory.RangedFinish)));

        [Fact]
        public void OffHandHit_TakesTheSubWeaponsSpark()
        {
            var scene = new Scene();
            SwingOffHand(scene);
            Assert.Equal(new[] { (ActionEffectEventKind.SharedRoutine, AttackerId, TargetId, "hitl") }, Shown(scene.Land(ActionResolution.Hit)));
        }

        /// <summary>One attacker's main-hand then off-hand hits take each hand's spark (the two are cached apart).</summary>
        [Fact]
        public void MainThenOffHandHits_TakeEachHandsSpark()
        {
            var scene = new Scene();
            Assert.Equal(new[] { (ActionEffectEventKind.SharedRoutine, AttackerId, TargetId, "hit1") }, Shown(scene.Land(ActionResolution.Hit)));
            SwingOffHand(scene);
            Assert.Equal(new[] { (ActionEffectEventKind.SharedRoutine, AttackerId, TargetId, "hitl") }, Shown(scene.Land(ActionResolution.Hit)));
        }

        /// <summary>A sub weapon without its own <c>efhl</c> (a shield, hand-to-hand) leaves the main weapon's spark.</summary>
        [Fact]
        public void OffHandHit_WithoutASubWeaponSpark_TakesTheMainWeapons()
        {
            var scene = new Scene(subWeapon: false);
            SwingOffHand(scene);
            Assert.Equal(new[] { (ActionEffectEventKind.SharedRoutine, AttackerId, TargetId, "hit1") }, Shown(scene.Land(ActionResolution.Hit)));
        }

        private static void SwingOffHand(Scene scene)
        {
            scene.AttackerEntity.Animation.EnqueueAction(new ActionRequest { Motion = ActionMotion.Swing, SubKind = 1, ReceivedTimestamp = Stopwatch.GetTimestamp() });
            scene.AttackerEntity.Animation.Advance(Tick, AnimationCategory.Combat, 0, scene.AttackerModel);
            Assert.True(scene.AttackerEntity.Animation.IsOffHandAttack);
        }

        [Fact]
        public void UnknownAttacker_StillGetsTheSharedEffects_ButNoSpark()
        {
            var scene = new Scene();
            var events = new List<ActionEffectEvent>();
            scene.TargetEntity.Animation.EnqueueReaction(new HitReaction(ActionResolution.Hit, 0f, 0, true, default, 99, 0, 0, Stopwatch.GetTimestamp(),
                new CombatActionResult { Info = 2 }, ActionCategory.BasicAttack));
            scene.TargetEntity.Animation.Advance(Tick, AnimationCategory.Combat, 0, scene.TargetModel);
            scene.Tracker.Step(scene.TargetEntity, events, _ => null, scene.Hits);
            Assert.Equal(new[] { (ActionEffectEventKind.SharedRoutine, 99u, TargetId, "crit") }, Shown(events));
        }

        /// <summary>
        /// Shared hit routines: a critical hit (<c>info</c> 2) starts <c>crit</c> for a player attacker (register 0x38) and
        /// <c>mcrt</c> for a monster; Blaze Spikes run <c>sb00</c> on the target; the sparks <c>hit1</c>, <c>hitl</c> and
        /// <c>sho1</c> the attacker's routines start.
        /// </summary>
        private static SharedHitRoutines Shared() => SharedHitRoutines.FromPayloads(new Dictionary<string, byte[]>
        {
            ["dada"] = SharedHitRoutineBuilder.Routine(
                SharedHitRoutineBuilder.IfEqual(0x2B, 2,
                    SharedHitRoutineBuilder.IfEqual(0x38, 1, SharedHitRoutineBuilder.Named(0x03, "crit")),
                    SharedHitRoutineBuilder.IfEqual(0x38, 0, SharedHitRoutineBuilder.Named(0x03, "mcrt"))),
                SharedHitRoutineBuilder.IfEqual(0x33, 1, SharedHitRoutineBuilder.Named(0x09, "sb00"))),
            ["crit"] = SharedHitRoutineBuilder.Routine(SharedHitRoutineBuilder.Named(0x02, "g140")),
            ["mcrt"] = SharedHitRoutineBuilder.Routine(SharedHitRoutineBuilder.Named(0x02, "g290")),
            ["sb00"] = SharedHitRoutineBuilder.Routine(SharedHitRoutineBuilder.Named(0x02, "gs00")),
            ["hit1"] = SharedHitRoutineBuilder.Routine(SharedHitRoutineBuilder.Named(0x02, "g010")),
            ["hitl"] = SharedHitRoutineBuilder.Routine(SharedHitRoutineBuilder.Named(0x02, "g010")),
            ["sho1"] = SharedHitRoutineBuilder.Routine(SharedHitRoutineBuilder.Named(0x02, "gs10")),
        }, _ => 0, _ => 0);

        [Fact]
        public void CriticalHitAndSpikes_AddTheSharedEffects()
        {
            var scene = new Scene();
            Assert.Equal(new[]
            {
                (ActionEffectEventKind.SharedRoutine, AttackerId, TargetId, "hit1"),
                (ActionEffectEventKind.SharedRoutine, AttackerId, TargetId, "crit"),
            }, Shown(scene.Land(ActionResolution.Hit, result: new CombatActionResult { Info = 2 })));
            Assert.Equal(new[]
            {
                (ActionEffectEventKind.SharedRoutine, AttackerId, TargetId, "hit1"),
                (ActionEffectEventKind.SharedRoutine, TargetId, AttackerId, "sb00"),
            }, Shown(scene.Land(ActionResolution.Hit, result: new CombatActionResult { HasReaction = true, ReactionKind = ActionReactKind.BlazeSpikes })));
        }

        /// <summary>
        /// The attacker's server id picks the critical hit's effect (#699): a monster (a dynamic entity, 0x01...) gets
        /// <c>mcrt</c> where a player gets <c>crit</c>, as retail's <c>crtl</c> picks <c>hi29</c> or <c>hi14</c>.
        /// </summary>
        [Fact]
        public void MonstersCriticalHit_TakesTheMonsterEffect()
        {
            const uint monster = 0x01064001;
            var scene = new Scene(attackerId: monster);
            Assert.Equal(new[]
            {
                (ActionEffectEventKind.SharedRoutine, monster, TargetId, "hit1"),
                (ActionEffectEventKind.SharedRoutine, monster, TargetId, "mcrt"),
            }, Shown(scene.Land(ActionResolution.Hit, result: new CombatActionResult { Info = 2 })));
        }

        /// <summary>A target first seen after it was hit replays nothing.</summary>
        [Fact]
        public void FirstSeen_ReplaysNoEarlierHit()
        {
            var scene = new Scene();
            scene.TargetEntity.Animation.EnqueueReaction(new HitReaction(ActionResolution.Hit, 0f, 0, true, default, AttackerId, 0, 0, Stopwatch.GetTimestamp(),
                default, ActionCategory.BasicAttack));
            scene.TargetEntity.Animation.Advance(Tick, AnimationCategory.Combat, 0, scene.TargetModel);
            var events = new List<ActionEffectEvent>();
            new ActionEffectTracker().Step(scene.TargetEntity, events, id => id == AttackerId ? scene.AttackerEntity : null, scene.Hits);
            Assert.Empty(events);
        }

        /// <summary>Until <c>ROM/0/0</c> is read nothing tells a shared routine from an unresolved link, so no spark starts.</summary>
        [Fact]
        public void BeforeTheSharedFileIsRead_NoSparkStarts() =>
            Assert.Empty(new Scene { Hits = null }.Land(ActionResolution.Hit));
    }
}
