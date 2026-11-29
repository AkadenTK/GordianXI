// tests/Gordian.App.Tests/Graphics/EntityFadeInTests.cs
using Gordian.App.Graphics;
using Gordian.Core.Resources.Models;
using Gordian.Core.World;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// Entities fade in when a model is first drawn for them (#575): 16 retail frames, linear, from the first faded frame.
    /// </summary>
    public class EntityFadeInTests
    {
        private const uint Id = 0x01073013;
        private const double Frame = EntityFadeIn.RetailFrameSeconds;
        private static readonly EntityModel Look = new();

        [Fact]
        public void ANewModel_RampsLinearly_ToOpaque_Over16RetailFrames()
        {
            var fade = new EntityFadeIn();
            // The first drawn frame is already one retail frame in: never an invisible frame.
            Assert.Equal(1f / 16f, fade.Opacity(Id, Look, 1, fade: true, 100.0), 4);
            Assert.Equal(8f / 16f, fade.Opacity(Id, Look, 1, fade: true, 100.0 + 7 * Frame), 4);
            Assert.True(fade.IsFading(Id, 100.0 + 7 * Frame));
            Assert.Equal(15f / 16f, fade.Opacity(Id, Look, 1, fade: true, 100.0 + 14 * Frame), 4);
            Assert.Equal(1f, fade.Opacity(Id, Look, 1, fade: true, 100.0 + 15 * Frame), 4);
            Assert.False(fade.IsFading(Id, 100.0 + 15 * Frame));
            Assert.Equal(1f, fade.Opacity(Id, Look, 1, fade: true, 200.0));
        }

        [Fact]
        public void AModelShownWithoutAFade_IsOpaque_AndStaysSo()
        {
            var fade = new EntityFadeIn();
            Assert.Equal(1f, fade.Opacity(Id, Look, 1, fade: false, 100.0));
            // Drawn again in a later frame that would fade: it is the same model, already shown.
            Assert.Equal(1f, fade.Opacity(Id, Look, 1, fade: true, 100.1));
            Assert.False(fade.IsFading(Id, 100.1));
        }

        [Fact]
        public void AGearChange_FadesTheNewLookIn()
        {
            var fade = new EntityFadeIn();
            fade.Opacity(Id, Look, 1, fade: false, 100.0);
            var newLook = new EntityModel();
            Assert.Equal(1f / 16f, fade.Opacity(Id, newLook, 1, fade: true, 101.0), 4);
            Assert.True(fade.IsFading(Id, 101.2));
        }

        [Fact]
        public void AModelRebuiltFromNewFiles_DoesNotFade()
        {
            // A VFS reload clears the resource cache: the same look comes back as a new model of the next generation.
            var fade = new EntityFadeIn();
            fade.Opacity(Id, Look, 1, fade: true, 100.0);
            Assert.Equal(1f, fade.Opacity(Id, new EntityModel(), 2, fade: true, 200.0));
        }

        [Fact]
        public void AnEntityThatLeftTheList_FadesInAgain_WhenItComesBack()
        {
            var fade = new EntityFadeIn();
            var rarab = new WorldEntity(Id, 0x13, EntityType.Monster);
            var other = new WorldEntity(Id + 1, 0x14, EntityType.Monster);
            fade.Opacity(Id, Look, 1, fade: true, 100.0);
            fade.Opacity(Id + 1, Look, 1, fade: true, 100.0);

            fade.Retain(new[] { rarab, other });
            Assert.Equal(1f, fade.Opacity(Id, Look, 1, fade: true, 200.0));

            // Out of range (despawned, then gone from the world) and back with the same model.
            rarab.IsSpawned = false;
            fade.Retain(new[] { rarab, other });
            Assert.Equal(1f / 16f, fade.Opacity(Id, Look, 1, fade: true, 300.0), 4);
            fade.Retain(new[] { other });
            Assert.False(fade.IsFading(Id, 300.1));
            Assert.Equal(1f, fade.Opacity(Id + 1, Look, 1, fade: true, 300.1));
        }

        [Theory]
        [InlineData(true, false, 0f, true)]    // a clear screen
        [InlineData(true, false, 0.5f, true)]  // the loading screen lifting: what arrives now fades in
        [InlineData(true, false, 1f, false)]   // the loading screen black (zone-in, logging in)
        [InlineData(true, true, 0f, false)]    // held off: another world (a character switch)
        [InlineData(false, false, 0f, false)]  // the lobby's preview
        public void AFrame_FadesIn_UnlessBlackHeldOffOrTheLobby(bool fadeIn, bool heldOff, float loading, bool expected) =>
            Assert.Equal(expected, EntityRenderer.FrameFadesIn(fadeIn, heldOff, loading));

        [Fact]
        public void AHoldOff_LastsWhileModelsArePending_AndEndsOnceTheyAreBuilt()
        {
            var fade = new EntityFadeIn();
            Assert.False(fade.IsHeldOff(100.0));
            fade.HoldOff(100.0);
            Assert.True(fade.IsHeldOff(100.0));
            Assert.False(fade.EndFrame(modelsPending: true, 100.5));
            Assert.True(fade.IsHeldOff(100.5));
            Assert.False(fade.EndFrame(modelsPending: false, 101.0));
            Assert.False(fade.IsHeldOff(101.0));
            Assert.False(fade.EndFrame(modelsPending: true, 101.1)); // not held: nothing to end
        }

        [Fact]
        public void AHoldOff_EndsAtItsTimeLimit_WithModelsStillPending()
        {
            var fade = new EntityFadeIn();
            fade.HoldOff(100.0);
            Assert.False(fade.IsHeldOff(100.0 + EntityFadeIn.HoldSeconds));
            Assert.True(fade.EndFrame(modelsPending: true, 100.0 + EntityFadeIn.HoldSeconds));
            Assert.False(fade.EndFrame(modelsPending: true, 104.0));
        }

        [Fact]
        public void AnEventsActor_DoesNotFadeIn()
        {
            var npc = new WorldEntity(Id, 0x13, EntityType.Npc);
            Assert.True(EntityRenderer.FadesIn(true, npc));
            npc.IsInEvent = true;
            Assert.False(EntityRenderer.FadesIn(true, npc));
            npc.IsInEvent = false;
            Assert.False(EntityRenderer.FadesIn(false, npc));
        }

        [Fact]
        public void TheFade_IsTimed_NotPerDrawnFrame()
        {
            // Retail's fade lasts the same whether the entity is near, far or on screen for all of it (capture 2026-11-29):
            // the opacity follows the clock from the first faded frame, however few frames sampled it.
            var fade = new EntityFadeIn();
            fade.Opacity(Id, Look, 1, fade: true, 100.0);
            Assert.Equal(1f, fade.Opacity(Id, Look, 1, fade: true, 100.0 + EntityFadeIn.FadeSeconds));
        }
    }
}
