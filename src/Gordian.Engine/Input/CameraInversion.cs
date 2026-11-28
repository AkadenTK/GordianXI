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
        /// The inversion an input profile saved before #672 kept on Controls &amp; Input, or null when it inverted nothing.
        /// Those files carry <c>invertMouseX</c> / <c>invertMouseY</c> / <c>firstPersonInvertMouseX</c> /
        /// <c>firstPersonInvertMouseY</c> at the top level and <c>invertCameraX</c> / <c>invertCameraY</c> /
        /// <c>firstPersonInvertCameraX</c> / <c>firstPersonInvertCameraY</c> under <c>gamepadSettings</c>; this build
        /// keeps them unread in the extension data, so they survive a save. Each view reads what it used then: the
        /// first-person set only when that device's separate first-person settings were on, else the third-person one.
        /// An axis is inverted when the mouse or the pad had it inverted, because one row now drives both.
        /// </summary>
        public static CameraInversion? FromLegacyProfile(InputProfile profile)
        {
            var mouse = profile.ExtensionData;
            var pad = profile.GamepadSettings?.ExtensionData;
            bool mouseX = Read(mouse, "invertMouseX"), mouseY = Read(mouse, "invertMouseY");
            bool padX = Read(pad, "invertCameraX"), padY = Read(pad, "invertCameraY");
            bool separateMouse = profile.SeparateFirstPersonMouse;
            bool separatePad = profile.GamepadSettings?.SeparateFirstPersonCamera == true;
            var legacy = new CameraInversion(
                mouseX || padX,
                mouseY || padY,
                (separateMouse ? Read(mouse, "firstPersonInvertMouseX") : mouseX) || (separatePad ? Read(pad, "firstPersonInvertCameraX") : padX),
                (separateMouse ? Read(mouse, "firstPersonInvertMouseY") : mouseY) || (separatePad ? Read(pad, "firstPersonInvertCameraY") : padY));
            return legacy == default ? null : legacy;
        }

        /// <summary>A saved boolean, false when absent or not a boolean. File keys are matched without case, as the profile loader does.</summary>
        private static bool Read(Dictionary<string, JsonElement>? data, string key)
        {
            if (data == null) return false;
            foreach (var (name, value) in data)
            {
                if (string.Equals(name, key, StringComparison.OrdinalIgnoreCase)) return value.ValueKind == JsonValueKind.True;
            }
            return false;
        }
    }
}
