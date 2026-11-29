// tests/Gordian.Engine.Tests/Input/InputProfileSharingTests.cs
using Gordian.Engine.Input;
using Gordian.Core.Network;
using Gordian.Engine.Sessions;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Input
{
    /// <summary>Every multi-boxed character runs on its own copy of the user's input profile (#314), with per-view camera settings (#306).</summary>
    public class InputProfileSharingTests
    {
        private static CharacterSession NewSession(string name, uint id, InputProfileHub hub) =>
            new(name, id, $"user_{name}", new SessionNetworkManager("127.0.0.1", 54230), hub);

        [Fact]
        public void Clone_CopiesEverySetting_AndIsIndependent()
        {
            var profile = InputProfile.CreateFullNumpad();
            profile.MouseSensitivityX = 2f;
            profile.SeparateFirstPersonMouse = true;
            profile.FirstPersonMouseSensitivityY = 1.5f;
            profile.GamepadSettings.LeftStickDeadzone = 0.3f;
            profile.GamepadSettings.CameraSensitivityX = 1.8f;
            profile.GamepadSettings.SeparateFirstPersonCamera = true;
            profile.GamepadSettings.FirstPersonCameraSensitivityY = 2f;

            var copy = profile.Clone();
            Assert.Equal(2f, copy.MouseSensitivityX);
            Assert.True(copy.SeparateFirstPersonMouse);
            Assert.Equal(1.5f, copy.FirstPersonMouseSensitivityY);
            Assert.Equal(0.3f, copy.GamepadSettings.LeftStickDeadzone);
            Assert.Equal(1.8f, copy.GamepadSettings.CameraSensitivityX);
            Assert.True(copy.GamepadSettings.SeparateFirstPersonCamera);
            Assert.Equal(2f, copy.GamepadSettings.FirstPersonCameraSensitivityY);
            Assert.Equal(profile.GetChords(InputAction.Confirm), copy.GetChords(InputAction.Confirm));

            copy.GamepadSettings.LeftStickDeadzone = 0.1f;
            copy.Unbind(InputAction.Confirm, new InputChord(GordianKey.NumPad5));
            Assert.Equal(0.3f, profile.GamepadSettings.LeftStickDeadzone);
            Assert.Contains(new InputChord(GordianKey.NumPad5), profile.GetChords(InputAction.Confirm));
        }

        [Fact]
        public void EverySession_UsesTheUsersProfile_AndFollowsItsChanges()
        {
            var user = InputProfile.CreateFullNumpad();
            user.GamepadSettings.RightStickDeadzone = 0.25f;
            var hub = new InputProfileHub(user);
            using var first = NewSession("SharingTestA", 3, hub);
            using var second = NewSession("SharingTestB", 1, hub);

            foreach (var session in new[] { first, second })
            {
                Assert.NotSame(user, session.Locomotion.Profile);
                Assert.Equal("Full (Numpad)", session.Locomotion.Profile.Name);
                Assert.Equal(0.25f, session.Locomotion.Profile.GamepadSettings.RightStickDeadzone);
            }
            Assert.NotSame(first.Locomotion.Profile, second.Locomotion.Profile);

            hub.Edit(p => GamepadAssignments.Assign(p, GamepadAssignments.Functions[0], GamepadButton.B));
            foreach (var session in new[] { first, second })
            {
                Assert.True(session.Locomotion.Profile.TryGetAction(new InputChord(GamepadButton.B), out var action));
                Assert.Equal(InputAction.Confirm, action);
            }
        }

        [Fact]
        public void SessionCopies_AreTheirOwn_SoOneCharactersEditsStayWithIt()
        {
            var hub = new InputProfileHub(InputProfile.CreateCompact());
            using var first = NewSession("SharingTestA", 3, hub);
            using var second = NewSession("SharingTestB", 1, hub);

            first.Locomotion.Profile.GamepadSettings.CameraSensitivityX = 2.5f;
            Assert.Equal(1f, second.Locomotion.Profile.GamepadSettings.CameraSensitivityX);
            Assert.Equal(1f, hub.Profile.GamepadSettings.CameraSensitivityX);
        }

        [Fact]
        public void CameraSensitivity_FirstPersonFollowsThirdPersonUntilSeparated()
        {
            var profile = InputProfile.CreateCompact();
            profile.MouseSensitivityX = 2f;
            profile.FirstPersonMouseSensitivityX = 0.5f;
            Assert.Equal(profile.MouseCamera(false), profile.MouseCamera(true));

            profile.SeparateFirstPersonMouse = true;
            Assert.Equal(0.5f, profile.MouseCamera(true).SensitivityX);
            Assert.Equal(2f, profile.MouseCamera(false).SensitivityX);

            var pad = profile.GamepadSettings;
            pad.CameraSensitivityY = 1.5f;
            pad.FirstPersonCameraSensitivityY = 2.5f;
            Assert.Equal(1.5f, pad.Camera(true).SensitivityY);
            pad.SeparateFirstPersonCamera = true;
            Assert.Equal(2.5f, pad.Camera(true).SensitivityY);
            Assert.Equal(1.5f, pad.Camera(false).SensitivityY);
        }
    }
}
