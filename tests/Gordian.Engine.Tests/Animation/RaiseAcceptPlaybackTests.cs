// tests/Gordian.Engine.Tests/Animation/RaiseAcceptPlaybackTests.cs
using System.Numerics;
using Gordian.Core.Animation;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Core.World;
using Gordian.Engine.Animation;
using Gordian.Tests.Shared;
using Xunit;

namespace Gordian.Engine.Tests.Animation
{
    /// <summary>
    /// A KO'd character accepting a Raise (#812): LandSandBoat's 0x028 (a finished spell with spell id 0 on the character
    /// itself) plays the character's get-up <c>stnd</c> while it still lies dead; any other action from a dead actor waits
    /// as before.
    /// </summary>
    public sealed class RaiseAcceptPlaybackTests
    {
        private const uint CharacterId = 0x01000004;
        private const float Tick = 1f / 60f;

        private readonly CombatState _combat = new();
        private readonly WorldState _world = new();
        private readonly WorldEntity _character;
        private readonly EntityModel _model;

        public RaiseAcceptPlaybackTests()
        {
            _ = new ActionPlaybackQueue(_combat, _world);
            _character = new WorldEntity(CharacterId, 4, EntityType.Player) { Position = Vector3.Zero, Hpp = 0 };
            _world.UpsertEntity(_character);

            // The get-up and the release a spell's finish plays (shbk); no presentation library here.
            _model = new EntityModel { Name = "Test" };
            foreach (string name in new[] { "idl", "btl", "wlk", "run", "ded", "sh0", "std" })
            {
                _model.Animations[name] = new AnimationClip { Name = name, KeyFrameDuration = 1f, NumFrames = 101 };
            }
            _model.RawMotionRoutines["shbk"] = MotionRoutineDecoder.Decode(
                MotionRoutineBuilder.Routine(60, MotionRoutineBuilder.PlayClip("sh0?", 0, 60, 0, 10, 1)), "shbk")!;
            _model.RawMotionRoutines["stnd"] = MotionRoutineDecoder.Decode(
                MotionRoutineBuilder.Routine(200, MotionRoutineBuilder.PlayClip("std?", 0, 200, 0, 20, 1)), "stnd")!;
            _model.RebuildMotionRoutines();
        }

        private static CombatActionRecord MagicFinish(uint spellId, uint targetId)
        {
            var record = new CombatActionRecord { ActorId = CharacterId, Category = ActionCategory.MagicFinish, ActionId = spellId };
            var target = new CombatActionTargetRecord { TargetId = targetId };
            target.Results.Add(new CombatActionResult { Resolution = ActionResolution.Hit, Animation = 511 });
            record.Targets.Add(target);
            return record;
        }

        /// <summary>The routine the dead character's body plays after <paramref name="record"/>, or null.</summary>
        private string? PlayedWhileDead(CombatActionRecord record)
        {
            _character.Animation.Advance(0f, AnimationCategory.Death, 0, _model);
            _combat.RecordAction(record);
            for (int i = 0; i < 5; i++) _character.Animation.Advance(Tick, AnimationCategory.Death, 0, _model);
            return _character.Animation.ActiveRoutine?.Name;
        }

        [Fact]
        public void RaiseAccept_StandsTheDeadCharacterUp()
        {
            Assert.Equal((ActionMotion.Routine, "stnd"), ActionPlaybackQueue.MotionFor(MagicFinish(0, CharacterId)));
            Assert.Equal("stnd", PlayedWhileDead(MagicFinish(0, CharacterId)));
        }

        [Fact]
        public void SpellCastOnOneself_WaitsWhileDead()
        {
            Assert.Equal(ActionMotion.CastRelease, ActionPlaybackQueue.MotionFor(MagicFinish(43, CharacterId)).Motion);
            Assert.Null(PlayedWhileDead(MagicFinish(43, CharacterId)));
        }
    }
}
