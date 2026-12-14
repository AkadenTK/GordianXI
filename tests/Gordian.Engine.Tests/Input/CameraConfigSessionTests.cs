using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Gordian.Core.Config;
using Gordian.Core.Network;
using Gordian.Core.Resources.Ui;
using Gordian.Core.World;
using Gordian.Engine.Graphics;
using Gordian.Engine.Input;
using Gordian.Engine.Sessions;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Input;

public class CameraConfigSessionTests
{
    /// <summary>
    /// The settings file of a synthetic character built with no server or world, so under
    /// <c>CharConfig/Unknown/Unknown/&lt;name&gt;/</c> (#639).
    /// </summary>
    internal static string SettingsPath(string name) =>
        Path.Combine(CharacterConfigStorage.GetDirectory(new CharacterFolderKey(null, null, name)), StockUiSettings.ConfigFile.FileName);

    /// <summary>Removes a synthetic character's whole config folder, which may never have been created.</summary>
    internal static void DeleteSettings(string path)
    {
        string? folder = Path.GetDirectoryName(path);
        if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Theory]
    [InlineData(false, false, "pad")]
    [InlineData(false, true, "pad")]
    [InlineData(true, false, "pad")]
    [InlineData(true, true, "pad")]
    [InlineData(false, false, "mouse")]
    [InlineData(false, true, "mouse")]
    [InlineData(true, false, "mouse")]
    [InlineData(true, true, "mouse")]
    [InlineData(false, true, "keys")]
    [InlineData(true, true, "keys")]
    public void MenuChoice_ChangesMotion_Persists_AndSurvivesProfileReplacement(bool first, bool x, string device)
    {
        // Unique synthetic characters, disconnected network manager, no DATs or live profiles.
        string name = "CameraConfig_" + Guid.NewGuid().ToString("N");
        string path = SettingsPath(name);
        var hub = new InputProfileHub(InputProfile.CreateCompact());
        using var session = new CharacterSession(name, 1001, "fixture", new SessionNetworkManager("127.0.0.1", 54230), hub);
        session.World.UpsertEntity(new PlayerEntity(1001, 0) { IsSpawned = true });
        session.LocalPlayer.ServerId = 1001;
        Assert.True(StockUiConfigPages.TryGet(StockUiConfigPages.MouseCameraPage, out var definition));
        var axisRows = definition.Rows.OfType<StockUiOptionRow>().Where(r => r.Key is
            StockUiSettingKey.ThirdPersonInvertX or StockUiSettingKey.ThirdPersonInvertY or
            StockUiSettingKey.FirstPersonInvertX or StockUiSettingKey.FirstPersonInvertY).ToArray();
        var buttons = axisRows.SelectMany(r => r.Choices).Select(c => new UiMenuButton
        {
            ButtonId = (short)c.ButtonId, Width = 88, Height = 16,
        }).ToList();
        var menus = new StockUiMenuController
        {
            Settings = session.ActionService.UiSettings,
            Library = UiResourceLibrary.FromDefinitions(new[] { new UiMenuDefinition
            {
                Name = StockUiConfigPages.MouseCameraPage,
                Frame = new UiMenuFrame { Width = 366, Height = 248 },
                Buttons = buttons,
            }}),
        };
        Assert.True(menus.Open(StockUiConfigPages.MouseCameraPage));
        var key = Key(first, x);
        var row = axisRows.Single(r => r.Key == key);
        void Choose(StockUiOptionRow option, int value)
        {
            menus.Top!.SelectedButtonId = option.ButtonFor(value);
            menus.Activate();
            Assert.True(menus.Top.IsMarked(option.ButtonFor(value)));
        }
        try
        {
            foreach (var axis in axisRows) Choose(axis, 0);
            var normal = Motion(session.Locomotion, session.InputState, first, device);
            // Absolute retail baseline for normalized right/up, not just opposite toggles.
            // Mouse has an independent, unchanged baseline; Q/E use the virtual pad X.
            Assert.Equal(device != "mouse" && first ? 1 : -1, Math.Sign(normal.X));
            Assert.Equal(device == "keys" ? 0 : 1, Math.Sign(normal.Y));
            var other = Motion(session.Locomotion, session.InputState, !first, device);
            Choose(row, 1);
            var inverted = Motion(session.Locomotion, session.InputState, first, device);
            Assert.NotEqual(0f, x ? normal.X : normal.Y);
            Assert.Equal(x ? -normal.X : normal.X, inverted.X, 4);
            Assert.Equal(x ? normal.Y : -normal.Y, inverted.Y, 4);
            Assert.Equal(other, Motion(session.Locomotion, session.InputState, !first, device));
            Assert.Equal(1, StockUiSettings.LoadOrDefault(path).GetValue(key));

            // The hub reloads a fresh profile, but character choices still win, without editing the hub.
            hub.SetProfile(InputProfile.CreateCompact());
            Assert.Equal(inverted, Motion(session.Locomotion, session.InputState, first, device));
            // The rows never touch the profile's separate first-person sensitivity (#672).
            Assert.False(session.Locomotion.Profile.SeparateFirstPersonMouse);
            Assert.False(session.Locomotion.Profile.GamepadSettings.SeparateFirstPersonCamera);

            // Read real persisted bytes into an independent settings/controller pair (not the store cache).
            var input = new InputState();
            var controller = new PlayerLocomotionController(input, hub.CreateSessionCopy(), session.World, session.LocalPlayer)
            {
                CameraInversion = CameraInversion.FromSettings(StockUiSettings.LoadOrDefault(path)),
            };
            Assert.Equal(inverted, Motion(controller, input, first, device));
            Choose(row, 0);
            Assert.Equal(normal, Motion(session.Locomotion, session.InputState, first, device));
            Assert.True(StockUiSettings.LoadOrDefault(path).HasValue(key));
            Assert.Equal(0, StockUiSettings.LoadOrDefault(path).GetValue(key));
        }
        finally { DeleteSettings(path); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SessionConstruction_PersistedNormalRowWinsOverAnOldInvertedProfile(bool first, bool x)
    {
        string name = "CameraReload_" + Guid.NewGuid().ToString("N");
        string path = SettingsPath(name);
        var user = CameraInversionTests.LegacyProfile("invertMouseX", "invertMouseY", "invertCameraX", "invertCameraY");
        var settings = new StockUiSettings();
        var key = Key(first, x);
        settings.SetValue(key, 0);
        settings.SaveToFile(path);
        try
        {
            using var session = new CharacterSession(name, 1001, "fixture",
                new SessionNetworkManager("127.0.0.1", 54230), new InputProfileHub(user));
            var inversion = session.Locomotion.CameraInversion;
            Assert.False(x ? inversion.X(first) : inversion.Y(first));
            Assert.True(x ? inversion.Y(first) : inversion.X(first));
            // The other view: the other axis keeps the profile's inversion. The same axis in first person followed a
            // chosen third-person row before #672 (no separate first-person settings here), so it seeds Normal.
            Assert.True(x ? inversion.Y(!first) : inversion.X(!first));
            Assert.Equal(first, x ? inversion.X(!first) : inversion.Y(!first));
            Assert.Equal(0, StockUiSettings.LoadOrDefault(path).GetValue(key));
            Assert.NotSame(settings, session.ActionService.UiSettings);
        }
        finally { DeleteSettings(path); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstPersonChoice_LeavesSensitivityBindingsAndOtherAxesAlone(bool separate)
    {
        string name = "CameraFirst_" + Guid.NewGuid().ToString("N");
        string path = SettingsPath(name);
        var user = InputProfile.CreateCompact();
        user.SeparateFirstPersonMouse = separate;
        user.MouseSensitivityX = 2f;
        user.FirstPersonMouseSensitivityX = 4f;
        var pad = user.GamepadSettings;
        pad.SeparateFirstPersonCamera = separate;
        pad.CameraSensitivityX = 1.3f;
        pad.FirstPersonCameraSensitivityX = 2.3f;
        pad.RightStickDeadzone = 0.25f;
        try
        {
            using var session = new CharacterSession(name, 1001, "fixture",
                new SessionNetworkManager("127.0.0.1", 54230), new InputProfileHub(user));
            var profile = session.Locomotion.Profile;
            var bindings = profile.GetChords(InputAction.CameraPanRight).ToArray();
            var beforeMouse = profile.MouseCamera(true);
            var beforePad = profile.GamepadSettings.Camera(true);
            Assert.Equal(new CameraInversion(true, true, false, false), session.Locomotion.CameraInversion);

            session.ActionService.UiSettings.SetValue(StockUiSettingKey.FirstPersonInvertX, 1);
            Assert.Equal(new CameraInversion(true, true, FirstPersonX: true, FirstPersonY: false), session.Locomotion.CameraInversion);
            Assert.Equal(separate, profile.SeparateFirstPersonMouse);
            Assert.Equal(separate, profile.GamepadSettings.SeparateFirstPersonCamera);
            Assert.Equal(beforeMouse, profile.MouseCamera(true));
            Assert.Equal(beforePad, profile.GamepadSettings.Camera(true));
            Assert.Equal(0.25f, profile.GamepadSettings.RightStickDeadzone);
            Assert.Equal(bindings, profile.GetChords(InputAction.CameraPanRight));
        }
        finally { DeleteSettings(path); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OtherConfigChanges_PreserveCharacterCameraMotionAcrossRefreshAndReload(bool first, bool x)
    {
        string name = "CombinedControls_" + Guid.NewGuid().ToString("N");
        string otherName = "CombinedOther_" + Guid.NewGuid().ToString("N");
        string reloadName = "CombinedReload_" + Guid.NewGuid().ToString("N");
        string path = SettingsPath(name);
        string otherPath = SettingsPath(otherName);
        string reloadPath = SettingsPath(reloadName);
        var hub = new InputProfileHub(InputProfile.CreateCompact());
        CharacterSession Create(string character)
        {
            var session = new CharacterSession(character, 1001, "fixture",
                new SessionNetworkManager("127.0.0.1", 54230), hub);
            session.World.UpsertEntity(new PlayerEntity(1001, 0) { IsSpawned = true });
            session.LocalPlayer.ServerId = 1001;
            return session;
        }
        var axis = Key(first, x);
        try
        {
            using var session = Create(name);
            using var other = Create(otherName);
            foreach (var row in CameraInversion.Rows) session.ActionService.UiSettings.SetValue(row, 0);
            var normal = Motion(session.Locomotion, session.InputState, first, "pad");
            Assert.Equal(first ? 1 : -1, Math.Sign(normal.X));
            Assert.Equal(1, Math.Sign(normal.Y));
            var otherNormal = Motion(other.Locomotion, other.InputState, first, "pad");
            session.ActionService.UiSettings.SetValue(axis, 1);
            other.ActionService.UiSettings.SetValue(StockUiSettingKey.KeyboardSize, 2);
            var expected = new Vector2(x ? -normal.X : normal.X, x ? normal.Y : -normal.Y);
            Assert.NotEqual(0f, x ? normal.X : normal.Y);
            foreach (int size in new[] { 0, 1, 2, 0 })
            {
                session.ActionService.UiSettings.SetValue(StockUiSettingKey.KeyboardSize, size);
                Check(session, size, expected);
                Check(other, 2, otherNormal);
                hub.SetProfile(InputProfile.CreateCompact());
                Check(session, size, expected);
                Check(other, 2, otherNormal);

                // Bypass the settings store cache: fresh character, actual persisted bytes, fresh session.
                Directory.CreateDirectory(Path.GetDirectoryName(reloadPath)!);
                File.Copy(path, reloadPath, overwrite: true);
                using var reload = Create(reloadName);
                Check(reload, size, expected);
                Assert.Equal(size, StockUiSettings.LoadOrDefault(path).GetValue(StockUiSettingKey.KeyboardSize));
                Assert.Equal(1, StockUiSettings.LoadOrDefault(path).GetValue(axis));
                // Each iteration must have a new cache key as well as new bytes.
                reloadName = "CombinedReload_" + Guid.NewGuid().ToString("N");
                DeleteSettings(reloadPath);
                reloadPath = SettingsPath(reloadName);
            }
            void Check(CharacterSession candidate, int size, Vector2 motion)
            {
                // Other config choices must not change this character's camera or another character's choices.
                Assert.Equal(size, candidate.ActionService.UiSettings.GetValue(StockUiSettingKey.KeyboardSize));
                Assert.Equal(motion, Motion(candidate.Locomotion, candidate.InputState, first, "pad"));
                Assert.Equal(CameraInversion.FromSettings(candidate.ActionService.UiSettings), candidate.Locomotion.CameraInversion);
            }
        }
        finally
        {
            DeleteSettings(path);
            DeleteSettings(otherPath);
            DeleteSettings(reloadPath);
        }
    }

    /// <summary>The Mouse/Cam. row for a view and axis.</summary>
    internal static StockUiSettingKey Key(bool first, bool x) => (first, x) switch
    {
        (true, true) => StockUiSettingKey.FirstPersonInvertX,
        (true, false) => StockUiSettingKey.FirstPersonInvertY,
        (false, true) => StockUiSettingKey.ThirdPersonInvertX,
        _ => StockUiSettingKey.ThirdPersonInvertY,
    };

    /// <summary>
    /// The camera keys (Right and Up held) follow the third-person rows, as retail's arrows do (#1146): from Normal / Normal,
    /// an Inverted row reverses its own axis only, and the first-person turn ignores the third-person rows.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThirdPersonCameraKeys_FollowTheRows(bool x)
    {
        string name = "CameraArrows_" + Guid.NewGuid().ToString("N");
        string path = SettingsPath(name);
        try
        {
            using var session = new CharacterSession(name, 1001, "fixture",
                new SessionNetworkManager("127.0.0.1", 54230), new InputProfileHub(InputProfile.CreateCompact()));
            session.World.UpsertEntity(new PlayerEntity(1001, 0) { IsSpawned = true });
            session.LocalPlayer.ServerId = 1001;
            var settings = session.ActionService.UiSettings;
            foreach (var row in CameraInversion.Rows) settings.SetValue(row, 0);
            var normal = Motion(session.Locomotion, session.InputState, first: false, "arrows");
            var firstPerson = Motion(session.Locomotion, session.InputState, first: true, "arrows");
            // Normal: Right turns the yaw down and Up raises the pitch (the retail client's Normal turn, 2026-12-12).
            Assert.Equal(-1, Math.Sign(normal.X));
            Assert.Equal(1, Math.Sign(normal.Y));
            settings.SetValue(Key(false, x), 1);
            var inverted = Motion(session.Locomotion, session.InputState, first: false, "arrows");
            Assert.Equal(x ? -normal.X : normal.X, inverted.X, 4);
            Assert.Equal(x ? normal.Y : -normal.Y, inverted.Y, 4);
            Assert.Equal(firstPerson, Motion(session.Locomotion, session.InputState, first: true, "arrows"));
        }
        finally { DeleteSettings(path); }
    }

    internal static Vector2 Motion(PlayerLocomotionController controller, InputState input, bool first, string device)
    {
        controller.CameraMode = first ? CameraMode.FirstPerson : CameraMode.ThirdPersonOrbital;
        controller.CameraYaw = 180f;
        controller.CameraPitch = 10f;
        if (device == "pad") input.SetGamepadState(new GamepadState(true, GamepadButton.None, Vector2.Zero, new Vector2(0.5f, 0.5f), 0, 0));
        else if (device == "mouse") input.AddMouseDelta(5f, 5f);
        else if (device == "arrows") { input.SetKeyDown(GordianKey.Right); input.SetKeyDown(GordianKey.Up); } // the camera keys
        else input.SetKeyDown(GordianKey.E); // virtual right stick: compact keyboard pan
        controller.Update(TimeSpan.FromMilliseconds(16));
        if (device == "keys") input.SetKeyUp(GordianKey.E);
        if (device == "arrows") { input.SetKeyUp(GordianKey.Right); input.SetKeyUp(GordianKey.Up); }
        return new Vector2(controller.CameraYaw - 180f, controller.CameraPitch - 10f);
    }
}
