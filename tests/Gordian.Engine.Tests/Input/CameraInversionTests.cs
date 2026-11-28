// tests/Gordian.Engine.Tests/Input/CameraInversionTests.cs
using System;
using System.IO;
using System.Numerics;
using System.Text.Json.Nodes;
using Gordian.Core.Network;
using Gordian.Core.World;
using Gordian.Engine.Input;
using Gordian.Engine.Sessions;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Input
{
    /// <summary>
    /// The Mouse/Cam. config rows are the only source of camera inversion (#672), and an input profile saved before
    /// #672 seeds a character's unchosen rows once.
    /// </summary>
    public sealed class CameraInversionTests
    {
        /// <summary>
        /// A compact profile saved by a build before #672: each named old inversion key set to true. Keys starting
        /// with <c>invertCamera</c> or <c>firstPersonInvertCamera</c> go under <c>gamepadSettings</c>, the rest at the
        /// top level, as those builds wrote them.
        /// </summary>
        internal static InputProfile LegacyProfile(params string[] invertedKeys) => LegacyProfile(separateMouse: false, separatePad: false, invertedKeys);

        internal static InputProfile LegacyProfile(bool separateMouse, bool separatePad, params string[] invertedKeys)
        {
            var profile = InputProfile.CreateCompact();
            profile.SeparateFirstPersonMouse = separateMouse;
            profile.GamepadSettings.SeparateFirstPersonCamera = separatePad;
            var json = JsonNode.Parse(profile.SaveToJson())!.AsObject();
            foreach (string key in invertedKeys)
            {
                var target = key.Contains("Camera") ? json["gamepadSettings"]!.AsObject() : json;
                target[key] = true;
            }
            return InputProfile.FromJson(json.ToJsonString());
        }

        private static CharacterSession NewSession(string name, InputProfile user)
        {
            var session = new CharacterSession(name, 1001, "fixture", new SessionNetworkManager("127.0.0.1", 54230), new InputProfileHub(user));
            session.World.UpsertEntity(new PlayerEntity(1001, 0) { IsSpawned = true });
            session.LocalPlayer.ServerId = 1001;
            return session;
        }

        [Fact]
        public void FromSettings_UnchosenRowsAreNormal()
        {
            Assert.Equal(default, CameraInversion.FromSettings(new StockUiSettings()));
        }

        [Fact]
        public void FromSettings_EachRowSetsOnlyItsViewAndAxis()
        {
            var settings = new StockUiSettings();
            settings.SetValue(StockUiSettingKey.FirstPersonInvertY, 1);
            var inversion = CameraInversion.FromSettings(settings);
            Assert.Equal(new CameraInversion(false, false, false, FirstPersonY: true), inversion);
            Assert.True(inversion.Y(firstPerson: true));
            Assert.False(inversion.Y(firstPerson: false));
            Assert.False(inversion.X(firstPerson: true));
        }

        [Fact]
        public void IsInverted_ReadsTheFieldEachRowSets()
        {
            foreach (var row in CameraInversion.Rows)
            {
                var settings = new StockUiSettings();
                settings.SetValue(row, 1);
                var inversion = CameraInversion.FromSettings(settings);
                foreach (var other in CameraInversion.Rows) Assert.Equal(other == row, inversion.IsInverted(other));
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => default(CameraInversion).IsInverted(StockUiSettingKey.KeyboardSize));
        }

        [Fact]
        public void FromLegacyProfile_IsNull_WhenTheProfileNeverInverted()
        {
            Assert.Null(CameraInversion.FromLegacyProfile(InputProfile.CreateCompact()));
            Assert.Null(CameraInversion.FromLegacyProfile(InputProfile.FromJson(
                "{ \"invertMouseX\": false, \"gamepadSettings\": { \"invertCameraY\": false } }")));
        }

        [Fact]
        public void FromLegacyProfile_SharedSet_InvertsBothViews()
        {
            // Separate first-person settings off: first person used the third-person inversion.
            var legacy = CameraInversion.FromLegacyProfile(LegacyProfile("invertMouseY", "firstPersonInvertMouseX"));
            Assert.Equal(new CameraInversion(false, ThirdPersonY: true, false, FirstPersonY: true), legacy);
        }

        [Fact]
        public void FromLegacyProfile_SeparateSet_ReadsTheFirstPersonValues()
        {
            var legacy = CameraInversion.FromLegacyProfile(LegacyProfile(separateMouse: false, separatePad: true,
                "invertCameraY", "firstPersonInvertCameraX"));
            Assert.Equal(new CameraInversion(false, ThirdPersonY: true, FirstPersonX: true, false), legacy);
        }

        [Fact]
        public void FromLegacyProfile_InvertsAnAxis_WhenEitherDeviceDid()
        {
            var legacy = CameraInversion.FromLegacyProfile(LegacyProfile("invertMouseY", "invertCameraX"));
            Assert.Equal(new CameraInversion(true, true, true, true), legacy);
        }

        [Fact]
        public void FromLegacyProfile_MatchesKeysWithoutCase()
        {
            var legacy = CameraInversion.FromLegacyProfile(InputProfile.FromJson("{ \"InvertMouseX\": true }"));
            Assert.Equal(new CameraInversion(ThirdPersonX: true, false, FirstPersonX: true, false), legacy);
        }

        [Fact]
        public void LegacyKeys_SurviveASave_SoEveryCharacterCanStillBeSeeded()
        {
            var profile = LegacyProfile("invertMouseY", "invertCameraX");
            profile.MouseSensitivityX = 2f; // an edit on Controls & Input saves the profile
            var reloaded = InputProfile.FromJson(profile.SaveToJson());
            Assert.Equal(new CameraInversion(true, true, true, true), CameraInversion.FromLegacyProfile(reloaded));
            Assert.Equal(CameraInversion.FromLegacyProfile(profile), CameraInversion.FromLegacyProfile(profile.Clone()));
        }

        /// <summary>The issue's test: a character with no row values behaves as Normal, for the stick and the mouse.</summary>
        [Theory]
        [InlineData(false, "pad")]
        [InlineData(true, "pad")]
        [InlineData(false, "mouse")]
        [InlineData(true, "mouse")]
        public void NoRowsChosen_BehavesAsNormal(bool first, string device)
        {
            string name = "CameraNone_" + Guid.NewGuid().ToString("N");
            string path = CameraConfigSessionTests.SettingsPath(name);
            try
            {
                using var session = NewSession(name, InputProfile.CreateCompact());
                Assert.Equal(default, session.Locomotion.CameraInversion);
                var motion = CameraConfigSessionTests.Motion(session.Locomotion, session.InputState, first, device);
                // The retail Normal baseline that CameraConfigSessionTests checks with every row set to Normal.
                Assert.Equal(device == "pad" && first ? 1 : -1, Math.Sign(motion.X));
                Assert.Equal(1, Math.Sign(motion.Y));
                foreach (var row in CameraInversion.Rows) Assert.False(session.ActionService.UiSettings.HasValue(row));
                Assert.False(File.Exists(path)); // nothing to seed, so nothing is written
            }
            finally { CameraConfigSessionTests.DeleteSettings(path); }
        }

        /// <summary>The issue's test: changing a row updates the mouse and the pad at once.</summary>
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void ChangingARow_UpdatesMouseAndPadAtOnce(bool first, bool x)
        {
            string name = "CameraBoth_" + Guid.NewGuid().ToString("N");
            string path = CameraConfigSessionTests.SettingsPath(name);
            try
            {
                using var session = NewSession(name, InputProfile.CreateCompact());
                var pad = CameraConfigSessionTests.Motion(session.Locomotion, session.InputState, first, "pad");
                var mouse = CameraConfigSessionTests.Motion(session.Locomotion, session.InputState, first, "mouse");
                session.ActionService.UiSettings.SetValue(CameraConfigSessionTests.Key(first, x), 1);
                Vector2 Flip(Vector2 v) => x ? new Vector2(-v.X, v.Y) : new Vector2(v.X, -v.Y);
                Assert.Equal(Flip(pad), CameraConfigSessionTests.Motion(session.Locomotion, session.InputState, first, "pad"));
                Assert.Equal(Flip(mouse), CameraConfigSessionTests.Motion(session.Locomotion, session.InputState, first, "mouse"));
            }
            finally { CameraConfigSessionTests.DeleteSettings(path); }
        }

        [Fact]
        public void OldInvertedProfile_SeedsTheCharactersRows_AndSavesThem()
        {
            string name = "CameraSeed_" + Guid.NewGuid().ToString("N");
            string path = CameraConfigSessionTests.SettingsPath(name);
            try
            {
                using var session = NewSession(name, LegacyProfile("invertCameraY"));
                Assert.Equal(new CameraInversion(false, true, false, true), session.Locomotion.CameraInversion);
                var saved = StockUiSettings.LoadOrDefault(path);
                foreach (var row in CameraInversion.Rows) Assert.True(saved.HasValue(row));
                Assert.Equal(1, saved.GetValue(StockUiSettingKey.ThirdPersonInvertY));
                Assert.Equal(1, saved.GetValue(StockUiSettingKey.FirstPersonInvertY));
                Assert.Equal(0, saved.GetValue(StockUiSettingKey.ThirdPersonInvertX));
                Assert.Equal(0, saved.GetValue(StockUiSettingKey.FirstPersonInvertX));
            }
            finally { CameraConfigSessionTests.DeleteSettings(path); }
        }

        [Fact]
        public void Seeding_HappensOnce_SoTheCharactersLaterChoiceWins()
        {
            string name = "CameraOnce_" + Guid.NewGuid().ToString("N");
            string path = CameraConfigSessionTests.SettingsPath(name);
            var user = LegacyProfile("invertMouseX");
            var hub = new InputProfileHub(user);
            try
            {
                using (var session = new CharacterSession(name, 1001, "fixture", new SessionNetworkManager("127.0.0.1", 54230), hub))
                {
                    Assert.True(session.Locomotion.CameraInversion.ThirdPersonX);
                    session.ActionService.UiSettings.SetValue(StockUiSettingKey.ThirdPersonInvertX, 0);
                    hub.SetProfile(user.Clone()); // a fresh copy of the same old profile
                    Assert.False(session.Locomotion.CameraInversion.ThirdPersonX);
                }
                Assert.Equal(0, StockUiSettings.LoadOrDefault(path).GetValue(StockUiSettingKey.ThirdPersonInvertX));
            }
            finally { CameraConfigSessionTests.DeleteSettings(path); }
        }
    }
}
