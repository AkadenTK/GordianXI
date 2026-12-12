// src/Gordian.Engine/Input/CameraInversion.cs
// Clean-room camera axis inversion for GordianXI, set per character by the in-game Mouse/Cam. config rows.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Gordian.Engine.Ui;

namespace Gordian.Engine.Input
{
    /// <summary>
    /// Which camera axes are inverted, per view (#672). One character's Mouse/Cam. config rows (Third-Person and
    /// First-Person Camera X / Y Axis) are the only source, as in retail, and they apply to mouse look, the right stick
    /// and the keyboard pan keys alike. A fresh character's third-person rows are Inverted, as retail's (#1146). The two
    /// views never share a value: first person uses only the first-person rows. Controls &amp; Input keeps sensitivity,
    /// which retail has no rows for.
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

        /// <summary>The inversion the character's Mouse/Cam. rows select; a row never chosen takes its default (<see cref="StockUiSettings.GetValue"/>).</summary>
        public static CameraInversion FromSettings(StockUiSettings settings) => new(
            settings.IsOn(StockUiSettingKey.ThirdPersonInvertX),
            settings.IsOn(StockUiSettingKey.ThirdPersonInvertY),
            settings.IsOn(StockUiSettingKey.FirstPersonInvertX),
            settings.IsOn(StockUiSettingKey.FirstPersonInvertY));

        /// <summary>
        /// What the build before #672 applied for one character, or null when <paramref name="profile"/> has none of the
        /// keys such a build saved. Those builds always wrote <c>invertMouseX</c> / <c>invertMouseY</c> /
        /// <c>firstPersonInvertMouseX</c> / <c>firstPersonInvertMouseY</c> at the top level and <c>invertCameraX</c> /
        /// <c>invertCameraY</c> / <c>firstPersonInvertCameraX</c> / <c>firstPersonInvertCameraY</c> under
        /// <c>gamepadSettings</c>. This build keeps them unread in the extension data, so they survive a save.
        /// <para>The rules follow that build (#668): a Mouse/Cam. row the character chose replaced the profile value of
        /// its view and axis for both devices; an unchosen first-person row used the device's first-person value when
        /// its separate first-person settings were on, else the third-person one (a chosen third-person row included).
        /// "Were on" is the flag that build saved (<see cref="PinLegacySeparateSettings"/>), not the live one, which covers
        /// sensitivity only. An axis is inverted when the mouse or the pad had it inverted, because one row drives both.</para>
        /// </summary>
        public static CameraInversion? FromLegacyProfile(InputProfile profile, StockUiSettings settings)
        {
            if (!HasLegacyKeys(profile)) return null;
            var top = profile.ExtensionData;
            var pad = profile.GamepadSettings?.ExtensionData;
            bool? mouseX = Find(top, "invertMouseX"), mouseY = Find(top, "invertMouseY");
            bool? mouseFirstX = Find(top, "firstPersonInvertMouseX"), mouseFirstY = Find(top, "firstPersonInvertMouseY");
            bool? padX = Find(pad, "invertCameraX"), padY = Find(pad, "invertCameraY");
            bool? padFirstX = Find(pad, "firstPersonInvertCameraX"), padFirstY = Find(pad, "firstPersonInvertCameraY");

            bool separateMouse = Find(top, PinnedSeparateMouseKey) ?? profile.SeparateFirstPersonMouse;
            bool separatePad = Find(pad, PinnedSeparatePadKey) ?? profile.GamepadSettings?.SeparateFirstPersonCamera == true;
            bool? rowX = Row(settings, StockUiSettingKey.ThirdPersonInvertX), rowY = Row(settings, StockUiSettingKey.ThirdPersonInvertY);
            bool thirdMouseX = rowX ?? mouseX == true, thirdMouseY = rowY ?? mouseY == true;
            bool thirdPadX = rowX ?? padX == true, thirdPadY = rowY ?? padY == true;
            return new CameraInversion(
                thirdMouseX || thirdPadX,
                thirdMouseY || thirdPadY,
                (separateMouse ? mouseFirstX == true : thirdMouseX) || (separatePad ? padFirstX == true : thirdPadX),
                (separateMouse ? mouseFirstY == true : thirdMouseY) || (separatePad ? padFirstY == true : thirdPadY));
        }

        /// <summary>True when the profile holds any of the inversion keys a build before #672 saved.</summary>
        private static bool HasLegacyKeys(InputProfile profile)
        {
            var top = profile.ExtensionData;
            var pad = profile.GamepadSettings?.ExtensionData;
            return Find(top, "invertMouseX") != null || Find(top, "invertMouseY") != null
                || Find(top, "firstPersonInvertMouseX") != null || Find(top, "firstPersonInvertMouseY") != null
                || Find(pad, "invertCameraX") != null || Find(pad, "invertCameraY") != null
                || Find(pad, "firstPersonInvertCameraX") != null || Find(pad, "firstPersonInvertCameraY") != null;
        }

        /// <summary>The extension-data key that keeps the mouse's separate first-person flag as a build before #672 saved it.</summary>
        private const string PinnedSeparateMouseKey = "separateFirstPersonMouseBefore672";

        /// <summary>The <c>gamepadSettings</c> extension-data key that keeps the pad's separate first-person flag as a build before #672 saved it.</summary>
        private const string PinnedSeparatePadKey = "separateFirstPersonCameraBefore672";

        /// <summary>
        /// Keeps the separate first-person flags of a profile saved before #672 as that build saved them, once, when the
        /// profile loads (<see cref="InputProfile.FromJson"/>). The flags stay on Controls &amp; Input for sensitivity, so
        /// a player may change them before every character has been seeded; <see cref="FromLegacyProfile"/> reads these
        /// pinned copies instead. Does nothing for a profile without the old inversion keys, or one already pinned.
        /// </summary>
        internal static void PinLegacySeparateSettings(InputProfile profile)
        {
            if (!HasLegacyKeys(profile)) return;
            Pin(profile.ExtensionData ??= new Dictionary<string, JsonElement>(), PinnedSeparateMouseKey, profile.SeparateFirstPersonMouse);
            if (profile.GamepadSettings is { } pad)
                Pin(pad.ExtensionData ??= new Dictionary<string, JsonElement>(), PinnedSeparatePadKey, pad.SeparateFirstPersonCamera);
        }

        private static void Pin(Dictionary<string, JsonElement> data, string key, bool value)
        {
            if (Find(data, key) == null) data[key] = JsonSerializer.SerializeToElement(value);
        }

        /// <summary>The value of a row the character chose, or null when unchosen.</summary>
        private static bool? Row(StockUiSettings settings, StockUiSettingKey row) => settings.HasValue(row) ? settings.IsOn(row) : null;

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
