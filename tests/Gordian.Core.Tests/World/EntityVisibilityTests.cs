// tests/Gordian.Core.Tests/World/EntityVisibilityTests.cs
using Gordian.Core.World;
using Xunit;

namespace Gordian.Core.Tests.World
{
    /// <summary>
    /// Who draws an invisible character (#577 round 1). Retail, checked with capture-retail on local LandSandBoat
    /// (2026-11-15, West Ronfaure): another client draws a character under Invisible not at all (no body, shadow or name
    /// plate); the character's own client draws it at half alpha with its shadow and no plate.
    /// </summary>
    public class EntityVisibilityTests
    {
        [Fact]
        public void InvisibleCharacter_IsDrawnOnlyToItself()
        {
            var player = new PlayerEntity(0x01000002, 0x401) { Name = "Claude", IsSpawned = true };
            Assert.True(player.IsDrawn);
            Assert.True(player.IsDrawnToOthers);

            player.IsInvisible = true;
            Assert.True(player.IsDrawn);
            Assert.False(player.IsDrawnToOthers);
        }

        /// <summary>
        /// #777: retail keeps drawing a character that turns invisible in view until the action that made it so lands, then
        /// fades the body out (the maintainer's check, 2026-12-06, West Ronfaure: gone about 3.8 s after Invisible's finish).
        /// </summary>
        [Fact]
        public void TurningInvisibleInView_KeepsTheBodyUntilItFadesOut()
        {
            var player = new PlayerEntity(0x01000003, 0x402) { Name = "Astrolabe", IsSpawned = true };

            player.ApplyInvisible(true, wasInView: true);
            Assert.True(player.IsInvisible);
            Assert.True(player.KeepsInvisibleBody);
            Assert.True(player.IsDrawnToOthers);
            Assert.Equal(1f, player.InvisibleBodyOpacity(WorldEntity.ClockSeconds + 60));

            double fadeStart = 100.0;
            player.FadeOutInvisibleBody(fadeStart);
            Assert.False(player.KeepsInvisibleBody);
            Assert.Equal(1f, player.InvisibleBodyOpacity(fadeStart));
            Assert.Equal(0.5f, player.InvisibleBodyOpacity(fadeStart + WorldEntity.InvisibleFadeOutSeconds / 2), 3);
            Assert.Equal(0f, player.InvisibleBodyOpacity(fadeStart + WorldEntity.InvisibleFadeOutSeconds + 1e-6));
        }

        [Fact]
        public void FadeOutInvisibleBody_SecondLandingDoesNotRestartTheFade()
        {
            var player = new PlayerEntity(0x01000009, 0x408) { IsSpawned = true };
            player.ApplyInvisible(true, wasInView: true);
            Assert.True(player.FadeOutInvisibleBody(100.0));

            Assert.False(player.FadeOutInvisibleBody(110.0));

            Assert.Equal(0f, player.InvisibleBodyOpacity(100.0 + WorldEntity.InvisibleFadeOutSeconds + 1e-6));
        }

        [Fact]
        public void FadedInvisibleBody_IsNoLongerDrawnToOthers()
        {
            var player = new PlayerEntity(0x01000004, 0x403) { IsSpawned = true };
            player.ApplyInvisible(true, wasInView: true);

            player.FadeOutInvisibleBody(WorldEntity.ClockSeconds - WorldEntity.InvisibleFadeOutSeconds / 2);
            Assert.True(player.IsDrawnToOthers); // half way through its fade by the renderer's clock

            var faded = new PlayerEntity(0x01000007, 0x406) { IsSpawned = true };
            faded.ApplyInvisible(true, wasInView: true);
            faded.FadeOutInvisibleBody(WorldEntity.ClockSeconds - WorldEntity.InvisibleFadeOutSeconds - 0.01);
            Assert.False(faded.IsDrawnToOthers);
        }

        [Fact]
        public void InvisibleWhenFirstSeen_IsNeverDrawnToOthers()
        {
            var player = new PlayerEntity(0x01000005, 0x404) { IsSpawned = true };

            player.ApplyInvisible(true, wasInView: false);

            Assert.False(player.KeepsInvisibleBody);
            Assert.False(player.IsDrawnToOthers);
            Assert.Equal(0f, player.InvisibleBodyOpacity(WorldEntity.ClockSeconds));
            player.FadeOutInvisibleBody(WorldEntity.ClockSeconds); // nothing kept, nothing to fade
            Assert.False(player.IsDrawnToOthers);
        }

        [Fact]
        public void InvisibleAgainAfterTheFlagCleared_KeepsTheBodyAgain()
        {
            var player = new PlayerEntity(0x01000006, 0x405) { IsSpawned = true };
            player.ApplyInvisible(true, wasInView: false);

            player.ApplyInvisible(false, wasInView: true);
            Assert.True(player.IsDrawnToOthers);
            Assert.Equal(1f, player.InvisibleBodyOpacity(WorldEntity.ClockSeconds));

            player.ApplyInvisible(true, wasInView: true);
            Assert.True(player.KeepsInvisibleBody);
        }

        [Fact]
        public void RepeatedInvisibleUpdate_DoesNotBringAFadedBodyBack()
        {
            var player = new PlayerEntity(0x01000008, 0x407) { IsSpawned = true };
            player.ApplyInvisible(true, wasInView: true);
            player.FadeOutInvisibleBody(0.0);

            player.ApplyInvisible(true, wasInView: true); // a General update with the flag still on

            Assert.False(player.KeepsInvisibleBody);
            Assert.False(player.IsDrawnToOthers);
        }

        [Fact]
        public void ComingBackIntoView_ForgetsAKeptBody()
        {
            // An NPC back from a despawn keeps its object: the body it kept before it left is not drawn again.
            var npc = new WorldEntity(0x01004010, 0x110, EntityType.Monster) { IsSpawned = true };
            npc.ApplyInvisible(true, wasInView: true);
            Assert.True(npc.KeepsInvisibleBody);

            npc.ApplyInvisible(true, wasInView: false);

            Assert.False(npc.KeepsInvisibleBody);
            Assert.False(npc.IsDrawnToOthers);
        }

        [Fact]
        public void InvisibleEventParticipant_IsStillDrawn()
        {
            var npc = new WorldEntity(0x010E6040, 0x40, EntityType.Npc) { Name = "Balasiel", IsSpawned = true, IsInvisible = true };
            Assert.False(npc.IsDrawnToOthers);
            npc.IsInEvent = true;
            Assert.True(npc.IsDrawnToOthers);
        }

        [Fact]
        public void HiddenEntity_IsDrawnToNobody()
        {
            var npc = new WorldEntity(0x010E6041, 0x41, EntityType.Npc) { Name = "Stand-in", IsSpawned = true, IsHidden = true };
            Assert.False(npc.IsDrawn);
            Assert.False(npc.IsDrawnToOthers);
        }
    }
}
