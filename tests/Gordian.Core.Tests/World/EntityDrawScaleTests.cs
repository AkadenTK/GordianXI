// tests/Gordian.Core.Tests/World/EntityDrawScaleTests.cs
using Gordian.Core.Resources.Models;
using Gordian.Core.World;
using Xunit;

namespace Gordian.Core.Tests.World
{
    /// <summary>
    /// The scale a character is drawn at (#717): its model's <c>info</c> byte for its size class, a player's race model by its
    /// build, a race-model NPC's at its race's medium size, an event's size over all of them; and its mount's or chair's share of it.
    /// </summary>
    public class EntityDrawScaleTests
    {
        /// <summary>A Tarutaru race model: the race DAT's <c>info</c> bytes 82 / 87 / 92 / 0 (ROM/46/93).</summary>
        private static readonly ModelBody Tarutaru = new(0.3f, new[] { 0.82f, 0.87f, 0.92f, 1f }, IsCharacter: true);

        /// <summary>A monster model: <c>info</c> bytes 85 / 100 / 115 / 140.</summary>
        private static readonly ModelBody Monster = new(4.0f, new[] { 0.85f, 1f, 1.15f, 1.4f }, IsCharacter: false);

        [Theory]
        [InlineData(0, 0.82f)]
        [InlineData(1, 0.87f)]
        [InlineData(2, 0.92f)]
        [InlineData(3, 0.87f)] // past large: the race DAT's byte 13 is no size
        public void Player_TakesItsRacesSizeForItsBuild(byte graphSize, float scale)
        {
            var player = new PlayerEntity(1, 1) { GraphSize = graphSize };
            Assert.Equal(scale, EntityDrawScale.Of(player, Tarutaru));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void RaceModelNpc_TakesItsRacesMediumSize_WhateverItsGraphSize(byte graphSize)
        {
            var npc = new WorldEntity(5, 5, EntityType.Npc) { GraphSize = graphSize };
            Assert.Equal(0.87f, EntityDrawScale.Of(npc, Tarutaru));
        }

        [Theory]
        [InlineData(EntityType.Npc)]
        [InlineData(EntityType.Monster)]
        [InlineData(EntityType.Player)] // a costume: a player drawn as a fixed model
        public void FixedModel_TakesItsInfoScaleForItsGraphSize(EntityType type)
        {
            var entity = new WorldEntity(5, 5, type) { GraphSize = 2 };
            Assert.Equal(1.15f, EntityDrawScale.Of(entity, Monster));
        }

        [Fact]
        public void ModelNotKnownOrWithoutInfo_IsDrawnAtOne()
        {
            var player = new PlayerEntity(1, 1) { GraphSize = 2 };
            Assert.Equal(1f, EntityDrawScale.Of(player));
            Assert.Equal(1f, EntityDrawScale.Of(player, new ModelBody(0.4f, null, IsCharacter: true)));
        }

        /// <summary>A Tarutaru's built model, as <see cref="Tarutaru"/>.</summary>
        private static EntityModel TarutaruModel() => new() { IsCharacter = true, SizeScales = new[] { 0.82f, 0.87f, 0.92f, 1f } };

        [Fact]
        public void MountShare_IsOneOverTheRacesMediumSize()
        {
            // A medium Tarutaru drawn at 0.87 rides a mount scaled by 1 / 0.87 against it: the race factor alone (#717).
            Assert.Equal(1f / 0.87f, EntityDrawScale.MountShareOf(TarutaruModel()), 4);
        }

        [Fact]
        public void Mount_TakesTheRidersBuild()
        {
            var player = new PlayerEntity(1, 1) { GraphSize = 2 };
            var tarutaru = TarutaruModel();
            Assert.Equal(0.92f / 0.87f, EntityDrawScale.Of(player, tarutaru) * EntityDrawScale.MountShareOf(tarutaru), 4);
        }

        [Fact]
        public void MountShare_IsOne_ForAFixedModel_NoInfo_OrNoModel()
        {
            Assert.Equal(1f, EntityDrawScale.MountShareOf(new EntityModel { SizeScales = new[] { 0.75f, 0.75f, 0.75f, 0.75f } }));
            Assert.Equal(1f, EntityDrawScale.MountShareOf(new EntityModel { IsCharacter = true }));
            Assert.Equal(1f, EntityDrawScale.MountShareOf(null));
        }

        [Fact]
        public void EventSize_WinsOverTheModels()
        {
            var npc = new WorldEntity(5, 5, EntityType.Npc) { GraphSize = 1, EventModelScale = 0.95f };
            Assert.Equal(0.95f, EntityDrawScale.Of(npc, Tarutaru));
        }
    }
}
