// src/Gordian.Engine/Input/CameraInversion.cs
// Clean-room camera axis inversion for GordianXI, set per character by the in-game Mouse/Cam. config rows.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Gordian.Engine.Ui;

namespace Gordian.Engine.Input
{
    /// <summary>
    /// Which camera axes are inverted, per view (#672). One character's Mouse/Cam. config rows (Third-Person and
    /// First-Person Camera X / Y Axis) are the only source, as in retail, and they apply to mouse look, the right stick
    /// and the keyboard pan keys alike. The default (all false) is Normal. The two views never share a value: first
    /// person uses only the first-person rows. Controls &amp; Input keeps sensitivity, which retail has no rows for.
    /// </summary>
    public readonly record struct CameraInversion(bool ThirdPersonX, bool ThirdPersonY, bool FirstPersonX, bool FirstPersonY)
    {
        /// <summary>True when the horizontal (yaw) axis is inverted in the view.</summary>
        public bool X(bool firstPerson) => firstPerson ? FirstPersonX : ThirdPersonX;

        /// <summary>True when the vertical (pitch) axis is inverted in the view.</summary>
        public bool Y(bool firstPerson) => firstPerson ? FirstPersonY : ThirdPersonY;

        /// <summary>The Mouse/Cam. rows, one per view and axis.</summary>
        public static IReadOnlyList<StockUiSettingKey> Rows { get; } = new[]
        {
            StockUiSettingKey.ThirdPersonInvertX, StockUiSettingKey.ThirdPersonInvertY,
            StockUiSettingKey.FirstPersonInvertX, StockUiSettingKey.FirstPersonInvertY,
        };

        /// <summary>True when the view and axis that <paramref name="row"/> (one of <see cref="Rows"/>) sets is inverted.</summary>
        public bool IsInverted(StockUiSettingKey row) => row switch
        {
            StockUiSettingKey.ThirdPersonInvertX => ThirdPersonX,
            StockUiSettingKey.ThirdPersonInvertY => ThirdPersonY,
            StockUiSettingKey.FirstPersonInvertX => FirstPersonX,
            StockUiSettingKey.FirstPersonInvertY => FirstPersonY,
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "Not a Mouse/Cam. axis row."),
        };

        /// <summary>The inversion the character's Mouse/Cam. rows select; a row never chosen is Normal.</summary>
        public static CameraInversion FromSettings(StockUiSettings settings) => new(
            settings.IsOn(StockUiSettingKey.ThirdPersonInvertX),
            settings.IsOn(StockUiSettingKey.ThirdPersonInvertY),
            settings.IsOn(StockUiSettingKey.FirstPersonInvertX),
            settings.IsOn(StockUiSettingKey.FirstPersonInvertY));

        /// <summary>
        /// What the build before #672 applied for one character, or null when <paramref name="profile"/> was not saved
        /// by such a build. Those builds wrote <c>invertMouseX</c> / <c>invertMouseY</c> / <c>firstPersonInvertMouseX</c> /
        /// <c>firstPersonInvertMouseY</c> at the top level and <c>invertCameraX</c> / <c>invertCameraY</c> /
        /// <c>firstPersonInvertCameraX</c> / <c>firstPersonInvertCameraY</c> under <c>gamepadSettings</c>, always, so
        /// their presence marks such a file. This build keeps them unread in the extension data, so they survive a save.
        /// <para>The rules follow that build (#668): a Mouse/Cam. row the character chose replaced the profile value of
        /// its view and axis for both devices; an unchosen first-person row used the device's first-person value when
        /// its separate first-person settings were on, else the third-person one (a chosen third-person row included).
        /// An axis is inverted when the mouse or the pad had it inverted, because one row now drives both.</para>
        /// </summary>
        public static CameraInversion? FromLegacyProfile(InputProfile profile, StockUiSettings settings)
        {
            var mouse = profile.ExtensionData;
            var pad = profile.GamepadSettings?.ExtensionData;
            if (!LegacyKeys.Any(k => Find(k.Device == 0 ? mouse : pad, k.Name) != null)) return null;
            bool? Row(StockUiSettingKey row) => settings.HasValue(row) ? settings.IsOn(row) : null;
            bool Third(bool? row, Dictionary<string, JsonElement>? data, string key) => row ?? Find(data, key) == true;
            bool First(bool separate, Dictionary<string, JsonElement>? data, string key, bool third) => separate ? Find(data, key) == true : third;

            bool? rowX = Row(StockUiSettingKey.ThirdPersonInvertX), rowY = Row(StockUiSettingKey.ThirdPersonInvertY);
            bool mouseX = Third(rowX, mouse, "invertMouseX"), mouseY = Third(rowY, mouse, "invertMouseY");
            bool padX = Third(rowX, pad, "invertCameraX"), padY = Third(rowY, pad, "invertCameraY");
            bool separateMouse = profile.SeparateFirstPersonMouse;
            bool separatePad = profile.GamepadSettings?.SeparateFirstPersonCamera == true;
            return new CameraInversion(
                mouseX || padX,
                mouseY || padY,
                First(separateMouse, mouse, "firstPersonInvertMouseX", mouseX) || First(separatePad, pad, "firstPersonInvertCameraX", padX),
                First(separateMouse, mouse, "firstPersonInvertMouseY", mouseY) || First(separatePad, pad, "firstPersonInvertCameraY", padY));
        }

        /// <summary>The inversion keys builds before #672 saved: device 0 at the profile's top level, 1 under <c>gamepadSettings</c>.</summary>
        private static readonly (int Device, string Name)[] LegacyKeys =
        {
            (0, "invertMouseX"), (0, "invertMouseY"), (0, "firstPersonInvertMouseX"), (0, "firstPersonInvertMouseY"),
            (1, "invertCameraX"), (1, "invertCameraY"), (1, "firstPersonInvertCameraX"), (1, "firstPersonInvertCameraY"),
        };

        /// <summary>A saved boolean, null when absent or not a boolean. File keys are matched without case, as the profile loader does.</summary>
        private static bool? Find(Dictionary<string, JsonElement>? data, string key)
        {
            if (data == null) return null;
            foreach (var (name, value) in data)
            {
                if (!string.Equals(name, key, StringComparison.OrdinalIgnoreCase)) continue;
                return value.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };
            }
            return null;
        }
    }
}
