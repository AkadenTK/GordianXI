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
        /// A compact profile saved by a build before #672, which wrote all eight old inversion keys: the named ones true,
        /// the rest false. Keys with <c>Camera</c> in the name go under <c>gamepadSettings</c>, the rest at the top level.
        /// </summary>
        internal static InputProfile LegacyProfile(params string[] invertedKeys) => LegacyProfile(separateMouse: false, separatePad: false, invertedKeys);

        internal static InputProfile LegacyProfile(bool separateMouse, bool separatePad, params string[] invertedKeys)
        {
            var profile = InputProfile.CreateCompact();
            profile.SeparateFirstPersonMouse = separateMouse;
            profile.GamepadSettings.SeparateFirstPersonCamera = separatePad;
            var json = JsonNode.Parse(profile.SaveToJson())!.AsObject();
            foreach (string key in OldKeys)
            {
                var target = key.Contains("Camera") ? json["gamepadSettings"]!.AsObject() : json;
                target[key] = Array.IndexOf(invertedKeys, key) >= 0;
            }
            return InputProfile.FromJson(json.ToJsonString());
        }

        private static readonly string[] OldKeys =
        {
            "invertMouseX", "invertMouseY", "firstPersonInvertMouseX", "firstPersonInvertMouseY",
            "invertCameraX", "invertCameraY", "firstPersonInvertCameraX", "firstPersonInvertCameraY",
        };

        /// <summary><see cref="CameraInversion.FromLegacyProfile"/> for a character with no rows chosen.</summary>
        private static CameraInversion? Legacy(InputProfile profile) => CameraInversion.FromLegacyProfile(profile, new StockUiSettings());

        private static CharacterSession NewSession(string name, InputProfile user)
        {
            var session = new CharacterSession(name, 1001, "fixture", new SessionNetworkManager("127.0.0.1", 54230), new InputProfileHub(user));
            session.World.UpsertEntity(new PlayerEntity(1001, 0) { IsSpawned = true });
            session.LocalPlayer.ServerId = 1001;
            return session;
        }

        /// <summary>Settings with every axis row chosen Normal, the baseline the row tests flip one row from.</summary>
        internal static StockUiSettings NormalRows()
        {
            var settings = new StockUiSettings();
            foreach (var row in CameraInversion.Rows) settings.SetValue(row, 0);
            return settings;
        }

        /// <summary>A fresh character starts as retail's does: third-person axes Inverted, first-person Normal (#1146).</summary>
        [Fact]
        public void FromSettings_UnchosenRowsAreRetailsFreshDefaults()
        {
            Assert.Equal(new CameraInversion(ThirdPersonX: true, ThirdPersonY: true, false, false), CameraInversion.FromSettings(new StockUiSettings()));
        }

        /// <summary>A settings file saved before #1146 keeps Normal for the rows it never set, so an existing camera does not flip.</summary>
        [Fact]
        public void FromSettings_AFileSavedBefore1146_KeepsNormalForItsUnchosenRows()
        {
            string dir = Path.Combine(Path.GetTempPath(), "gordian-camera-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string older = Path.Combine(dir, "older.json"), saved = Path.Combine(dir, "saved.json");
                File.WriteAllText(older, "{\"Values\": {\"KeyboardSize\": 0}}");
                var loaded = StockUiSettings.LoadOrDefault(older);
                Assert.Equal(default, CameraInversion.FromSettings(loaded));
                foreach (var row in CameraInversion.Rows) Assert.False(loaded.HasValue(row));

                // Saving it again (any setting change, the zoom at logout) keeps it an older file.
                loaded.SetValue(StockUiSettingKey.KeyboardSize, 1);
                loaded.SaveToFile(older);
                var again = StockUiSettings.LoadOrDefault(older);
                Assert.Equal(default, CameraInversion.FromSettings(again));
                foreach (var row in CameraInversion.Rows) Assert.False(again.HasValue(row));

                new StockUiSettings().SaveToFile(saved);
                Assert.Equal(new CameraInversion(true, true, false, false), CameraInversion.FromSettings(StockUiSettings.LoadOrDefault(saved)));
            }
            finally { Directory.Delete(dir, recursive: true); }
        }

        [Fact]
        public void FromSettings_EachRowSetsOnlyItsViewAndAxis()
        {
            var settings = NormalRows();
            settings.SetValue(StockUiSettingKey.FirstPersonInvertY, 1);
            var inversion = CameraInversion.FromSettings(settings);
            Assert.Equal(new CameraInversion(false, false, false, FirstPersonY: true), inversion);
            Assert.True(inversion.Y(firstPerson: true));
            Assert.False(inversion.Y(firstPerson: false));
            Assert.False(inversion.X(firstPerson: true));
        }

        [Theory]
        [InlineData(StockUiSettingKey.ThirdPersonInvertX)]
        [InlineData(StockUiSettingKey.ThirdPersonInvertY)]
        [InlineData(StockUiSettingKey.FirstPersonInvertX)]
        [InlineData(StockUiSettingKey.FirstPersonInvertY)]
        public void IsInverted_ReadsOnlyTheFieldTheRowSets(StockUiSettingKey row)
        {
            var settings = NormalRows();
            settings.SetValue(row, 1);
            var inversion = CameraInversion.FromSettings(settings);
            Assert.All(CameraInversion.Rows, other => Assert.Equal(other == row, inversion.IsInverted(other)));
        }

        [Fact]
        public void IsInverted_RejectsAKeyThatIsNotAnAxisRow()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => default(CameraInversion).IsInverted(StockUiSettingKey.KeyboardSize));
        }

        [Fact]
        public void FromLegacyProfile_IsNull_ForAProfileThisBuildCreated()
        {
            Assert.Null(Legacy(InputProfile.CreateCompact()));
            Assert.Null(Legacy(InputProfile.FromJson(InputProfile.CreateCompact().SaveToJson())));
        }

        [Fact]
        public void FromLegacyProfile_OldProfileWithNothingInverted_IsNormal()
        {
            Assert.Equal(default(CameraInversion), Legacy(LegacyProfile()));
            Assert.Equal(default(CameraInversion), Legacy(InputProfile.FromJson("{ \"gamepadSettings\": { \"invertCameraY\": false } }")));
        }

        [Fact]
        public void FromLegacyProfile_SharedSet_InvertsBothViews()
        {
            // Separate first-person settings off: first person used the third-person inversion.
            var legacy = Legacy(LegacyProfile("invertMouseY", "firstPersonInvertMouseX"));
            Assert.Equal(new CameraInversion(false, ThirdPersonY: true, false, FirstPersonY: true), legacy);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FromLegacyProfile_SeparateSet_ReadsTheFirstPersonValues(bool mouse)
        {
            var legacy = Legacy(mouse
                ? LegacyProfile(separateMouse: true, separatePad: false, "invertMouseY", "firstPersonInvertMouseX")
                : LegacyProfile(separateMouse: false, separatePad: true, "invertCameraY", "firstPersonInvertCameraX"));
            Assert.Equal(new CameraInversion(false, ThirdPersonY: true, FirstPersonX: true, false), legacy);
        }

        [Fact]
        public void FromLegacyProfile_InvertsAnAxis_WhenEitherDeviceDid()
        {
            var legacy = Legacy(LegacyProfile("invertMouseY", "invertCameraX"));
            Assert.Equal(new CameraInversion(true, true, true, true), legacy);
        }

        [Fact]
        public void FromLegacyProfile_MatchesKeysWithoutCase()
        {
            var legacy = Legacy(InputProfile.FromJson("{ \"InvertMouseX\": true }"));
            Assert.Equal(new CameraInversion(ThirdPersonX: true, false, FirstPersonX: true, false), legacy);
        }

        /// <summary>
        /// #668 wrote a chosen third-person row over the profile value for both devices, and an unchosen first-person
        /// row then followed it unless the device had separate first-person settings.
        /// </summary>
        [Theory]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        public void FromLegacyProfile_AChosenThirdPersonRowReplacesTheProfileValue(bool row, bool profileInverted, bool separate)
        {
            var settings = new StockUiSettings();
            settings.SetValue(StockUiSettingKey.ThirdPersonInvertY, row ? 1 : 0);
            var profile = profileInverted
                ? LegacyProfile(separate, separate, "invertMouseY", "invertCameraY")
                : LegacyProfile(separate, separate);
            var legacy = CameraInversion.FromLegacyProfile(profile, settings);
            Assert.NotNull(legacy);
            Assert.Equal(row, legacy.Value.ThirdPersonY);
            // Separate first-person settings kept their own (here false) values; otherwise first person followed the row.
            Assert.Equal(!separate && row, legacy.Value.FirstPersonY);
        }

        /// <summary>
        /// The separate first-person flags now cover sensitivity only, and a player may change them before every
        /// character is seeded: the seed reads them as the old build saved them, pinned when the profile loaded.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FromLegacyProfile_ReadsTheSeparateFlagsAsTheOldBuildSavedThem(bool mouse)
        {
            var profile = LegacyProfile(mouse ? "invertMouseY" : "invertCameraY");
            Assert.Equal(new CameraInversion(false, true, false, FirstPersonY: true), Legacy(profile));

            // Turned on for sensitivity on this build, then saved and loaded again.
            if (mouse) profile.SeparateFirstPersonMouse = true;
            else profile.GamepadSettings.SeparateFirstPersonCamera = true;
            var reloaded = InputProfile.FromJson(profile.SaveToJson());
            Assert.True(mouse ? reloaded.SeparateFirstPersonMouse : reloaded.GamepadSettings.SeparateFirstPersonCamera);
            Assert.Equal(new CameraInversion(false, true, false, FirstPersonY: true), Legacy(reloaded));
        }

        [Fact]
        public void PinLegacySeparateSettings_PinsAnOldProfile()
        {
            string json = LegacyProfile().SaveToJson();
            Assert.Contains("separateFirstPersonMouseBefore672", json);
            Assert.Contains("separateFirstPersonCameraBefore672", json);
        }

        [Fact]
        public void PinLegacySeparateSettings_SkipsAProfileWithoutTheOldKeys()
        {
            Assert.DoesNotContain("Before672", InputProfile.FromJson(InputProfile.CreateCompact().SaveToJson()).SaveToJson());
        }

        [Fact]
        public void LegacyKeys_SurviveASave_SoEveryCharacterCanStillBeSeeded()
        {
            var profile = LegacyProfile("invertMouseY", "invertCameraX");
            profile.MouseSensitivityX = 2f; // an edit on Controls & Input saves the profile
            var reloaded = InputProfile.FromJson(profile.SaveToJson());
            Assert.Equal(new CameraInversion(true, true, true, true), Legacy(reloaded));
            Assert.Equal(Legacy(profile), Legacy(profile.Clone()));
        }

        /// <summary>
        /// A new character with no row values turns as retail's fresh one: third person Inverted on both axes, first person
        /// Normal (#1146), for the stick and the mouse.
        /// </summary>
        [Theory]
        [InlineData(false, "pad")]
        [InlineData(true, "pad")]
        [InlineData(false, "mouse")]
        [InlineData(true, "mouse")]
        public void NoRowsChosen_TurnsAsRetailsFreshCharacter(bool first, string device)
        {
            string name = "CameraNone_" + Guid.NewGuid().ToString("N");
            string path = CameraConfigSessionTests.SettingsPath(name);
            try
            {
                using var session = NewSession(name, InputProfile.CreateCompact());
                Assert.Equal(new CameraInversion(true, true, false, false), session.Locomotion.CameraInversion);
                var motion = CameraConfigSessionTests.Motion(session.Locomotion, session.InputState, first, device);
                // The retail Normal baseline that CameraConfigSessionTests checks with every row set to Normal, reversed
                // on both axes in third person.
                int flip = first ? 1 : -1;
                Assert.Equal((device == "pad" && first ? 1 : -1) * flip, Math.Sign(motion.X));
                Assert.Equal(flip, Math.Sign(motion.Y));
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
                var key = CameraConfigSessionTests.Key(first, x);
                session.ActionService.UiSettings.SetValue(key, session.ActionService.UiSettings.IsOn(key) ? 0 : 1);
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
        public void OldProfileWithNothingInverted_StillSeedsNormal_SoALaterChoiceIsNotReadAsOld()
        {
            string name = "CameraSeedNormal_" + Guid.NewGuid().ToString("N");
            string path = CameraConfigSessionTests.SettingsPath(name);
            var hub = new InputProfileHub(LegacyProfile());
            try
            {
                using var session = new CharacterSession(name, 1001, "fixture", new SessionNetworkManager("127.0.0.1", 54230), hub);
                var saved = StockUiSettings.LoadOrDefault(path);
                foreach (var row in CameraInversion.Rows) Assert.Equal(0, saved.GetValue(row));
                foreach (var row in CameraInversion.Rows) Assert.True(saved.HasValue(row));

                // A third-person choice made on this build must not carry into first person on the next refresh.
                session.ActionService.UiSettings.SetValue(StockUiSettingKey.ThirdPersonInvertY, 1);
                hub.SetProfile(LegacyProfile());
                Assert.Equal(new CameraInversion(false, ThirdPersonY: true, false, false), session.Locomotion.CameraInversion);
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
