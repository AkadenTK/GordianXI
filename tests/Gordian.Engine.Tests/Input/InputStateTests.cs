// tests/Gordian.Engine.Tests/Input/InputStateTests.cs
using System;
using Gordian.Engine.Input;
using Xunit;

namespace Gordian.Engine.Tests.Input
{
    public sealed class InputStateTests
    {
        [Fact]
        public void KeyDownAndUp_TracksHeldState()
        {
            var state = new InputState();
            Assert.False(state.IsKeyHeld(GordianKey.W));

            state.SetKeyDown(GordianKey.W);
            Assert.True(state.IsKeyHeld(GordianKey.W));

            state.SetKeyUp(GordianKey.W);
            Assert.False(state.IsKeyHeld(GordianKey.W));
        }

        [Fact]
        public void FrameUpdate_ResolvesActiveAndTriggeredActions()
        {
            var state = new InputState();
            var profile = InputProfile.CreateCompact();

            // Press W (MoveForward)
            state.SetKeyDown(GordianKey.W);

            // Frame 1: Action should be both held and triggered
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.True(state.IsActionHeld(InputAction.MoveForward));
            Assert.True(state.WasActionTriggered(InputAction.MoveForward));
            Assert.False(state.WasActionReleased(InputAction.MoveForward));

            // Frame 2: Still held, but no longer triggered
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.True(state.IsActionHeld(InputAction.MoveForward));
            Assert.False(state.WasActionTriggered(InputAction.MoveForward));
            Assert.False(state.WasActionReleased(InputAction.MoveForward));

            // Release W
            state.SetKeyUp(GordianKey.W);

            // Frame 3: No longer held, now released
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.False(state.IsActionHeld(InputAction.MoveForward));
            Assert.False(state.WasActionTriggered(InputAction.MoveForward));
            Assert.True(state.WasActionReleased(InputAction.MoveForward));
        }

        [Fact]
        public void ModifierChord_DistinguishesBetweenPlainAndModifiedActions()
        {
            var state = new InputState();
            var profile = InputProfile.CreateCompact();

            // Tab = TargetNearest, Shift+Tab = TargetPrevious
            state.SetKeyDown(GordianKey.Tab);
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.True(state.IsActionHeld(InputAction.TargetNearest));
            Assert.False(state.IsActionHeld(InputAction.TargetPrevious));

            state.SetKeyUp(GordianKey.Tab);
            state.SetKeyDown(GordianKey.LeftShift);
            state.SetKeyDown(GordianKey.Tab);
            state.Update(profile, TimeSpan.FromMilliseconds(16));

            Assert.True(state.IsActionHeld(InputAction.TargetPrevious));
        }

        [Fact]
        public void AutorunToggle_TogglesOnTriggerAndCancelsOnMoveBackward()
        {
            var state = new InputState();
            var profile = InputProfile.CreateCompact();

            Assert.False(state.AutorunActive);

            // Trigger ToggleAutorun (R)
            state.SetKeyDown(GordianKey.R);
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.True(state.AutorunActive);

            // Release R
            state.SetKeyUp(GordianKey.R);
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.True(state.AutorunActive); // stays on!

            // Press MoveBackward (S)
            state.SetKeyDown(GordianKey.S);
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.False(state.AutorunActive); // automatically cancelled!
        }

        [Fact]
        public void WalkRunToggle_TogglesWalkingMode()
        {
            var state = new InputState();
            var profile = InputProfile.CreateCompact();

            Assert.False(state.IsWalking);

            // Trigger ToggleWalkRun (keypad /; the main slash key opens the chat line)
            state.SetKeyDown(GordianKey.NumPadDivide);
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.True(state.IsWalking);

            state.SetKeyUp(GordianKey.NumPadDivide);
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.True(state.IsWalking);

            // Toggle again
            state.SetKeyDown(GordianKey.NumPadDivide);
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.False(state.IsWalking);
        }

        [Fact]
        public void MouseDeltas_AccumulateAndResetOnConsume()
        {
            var state = new InputState();

            state.AddMouseDelta(15.5f, -8.0f);
            state.AddMouseWheel(1.0f);

            Assert.Equal(15.5f, state.MouseDeltaX);
            Assert.Equal(-8.0f, state.MouseDeltaY);
            Assert.Equal(1.0f, state.MouseWheelDelta);

            state.ConsumeMouseDeltas(out float dx, out float dy, out float wheel);

            Assert.Equal(15.5f, dx);
            Assert.Equal(-8.0f, dy);
            Assert.Equal(1.0f, wheel);

            Assert.Equal(0.0f, state.MouseDeltaX);
            Assert.Equal(0.0f, state.MouseDeltaY);
            Assert.Equal(0.0f, state.MouseWheelDelta);
        }

        /// <summary>
        /// #1039: with a menu open the keypad's movement keys stay movement (retail walks with the main menu, a shop's
        /// Buy / Sell, a selected log or the sub-target cursor up) while the arrows move the menu cursor.
        /// </summary>
        [Fact]
        public void MenuContext_KeepsTheKeypadsMovement_AndTheArrowsMenuMoves()
        {
            var profile = InputProfile.CreateFullNumpad();
            var dt = TimeSpan.FromMilliseconds(16);
            var state = new InputState { MenuContext = true };
            state.SetKeyDown(GordianKey.NumPad6);
            state.SetKeyDown(GordianKey.NumPad2);
            state.SetKeyDown(GordianKey.Up);
            state.Update(profile, dt);
            Assert.True(state.IsActionHeldRaw(InputAction.TurnRight));
            Assert.True(state.IsActionHeldRaw(InputAction.MoveBackward));
            Assert.False(state.IsActionHeldRaw(InputAction.MenuRight));
            Assert.False(state.IsActionHeldRaw(InputAction.MenuDown));
            Assert.True(state.WasActionTriggered(InputAction.MenuUp));
            Assert.False(state.IsActionHeldRaw(InputAction.CameraPitchUp));
        }

        /// <summary>
        /// #1039: the Full layout binds keypad 2 both to moving back and to the menu's Down; with a menu open it walks.
        /// </summary>
        [Fact]
        public void MenuContext_KeepsMovement_OfAKeyAlsoBoundToAMenuMove()
        {
            var profile = InputProfile.CreateFullNumpad();
            Assert.Contains(new InputChord(GordianKey.NumPad2), profile.GetChords(InputAction.MenuDown));
            var state = new InputState { MenuContext = true };
            state.SetKeyDown(GordianKey.NumPad2);
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.True(state.IsActionHeldRaw(InputAction.MoveBackward));
            Assert.False(state.IsActionHeldRaw(InputAction.MenuDown));
        }

        /// <summary>
        /// #1039: retail's keypad walks in every Keyboard Size, the compact ones included (local LSB, 2026-12-13), with a
        /// menu open too.
        /// </summary>
        [Theory]
        [InlineData(KeyboardMode.Compact1)]
        [InlineData(KeyboardMode.Compact2)]
        [InlineData(KeyboardMode.Full)]
        public void MenuContext_KeypadWalks_InEveryKeyboardSize(KeyboardMode mode)
        {
            var profile = KeyboardLayout.Catalog(mode);
            var state = new InputState();
            state.SetKeyDown(GordianKey.NumPad8);
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.True(state.IsActionHeldRaw(InputAction.MoveForward));

            state.SetKeyUp(GordianKey.NumPad8);
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            state.MenuContext = true;
            state.SetKeyDown(GordianKey.NumPad2);
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.True(state.IsActionHeldRaw(InputAction.MoveBackward));
            Assert.False(state.IsActionHeldRaw(InputAction.MenuDown));
        }

        /// <summary>#1039: a key with no movement binding still moves the cursor (the arrows are camera keys outside menus).</summary>
        [Fact]
        public void MenuContext_SharedCameraKeysStillMoveTheCursor()
        {
            var profile = InputProfile.CreateFullNumpad();
            var state = new InputState { MenuContext = true };
            state.SetKeyDown(GordianKey.Left);
            state.Update(profile, TimeSpan.FromMilliseconds(16));
            Assert.True(state.IsActionHeldRaw(InputAction.MenuLeft));
            Assert.False(state.IsActionHeldRaw(InputAction.CameraYawLeft));
        }
    }
}
