// src/Gordian.Engine/Input/GamepadSettings.cs
// Clean-room gamepad configuration parameters for GordianXI.

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gordian.Engine.Input
{
    /// <summary>
    /// Specifies how gamepad analog stick movement directs player locomotion.
    /// </summary>
    public enum GamepadLocomotionMode
    {
        /// <summary>
        /// Camera-relative 3D movement (FFXI Type A / Modern action standard):
        /// Tilting the stick directs the character relative to the current camera viewing angle.
        /// </summary>
        CameraRelative = 0,

        /// <summary>
        /// Character-relative / Tank steering (FFXI Type B):
        /// Stick Y controls forward/backward movement, Stick X turns the character left/right.
        /// </summary>
        CharacterRelative = 1
    }

    /// <summary>
    /// The camera sensitivity in effect for one view (first or third person), per axis. Inversion is not here: it is
    /// per character, from the Mouse/Cam. config rows (<see cref="CameraInversion"/>, #672).
    /// </summary>
    public readonly record struct CameraAxisSettings(float SensitivityX, float SensitivityY);

    /// <summary>
    /// Configuration options for gamepad analog thumbsticks, triggers, camera responsiveness, and vibration.
    /// </summary>
    public sealed class GamepadSettings
    {
        /// <summary>
        /// Saved keys this build does not read, written back unchanged so switching builds loses nothing (#358). Files
        /// saved before #672 keep their camera inversion here (<see cref="CameraInversion.FromLegacyProfile"/>).
        /// </summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? ExtensionData { get; set; }

        [JsonPropertyName("locomotionMode")]
        public GamepadLocomotionMode LocomotionMode { get; set; } = GamepadLocomotionMode.CameraRelative;

        [JsonPropertyName("leftStickDeadzone")]
        public float LeftStickDeadzone { get; set; } = 0.15f;

        [JsonPropertyName("rightStickDeadzone")]
        public float RightStickDeadzone { get; set; } = 0.15f;

        [JsonPropertyName("triggerThreshold")]
        public float TriggerThreshold { get; set; } = 0.15f;

        [JsonPropertyName("cameraSensitivityX")]
        public float CameraSensitivityX { get; set; } = 1.0f;

        [JsonPropertyName("cameraSensitivityY")]
        public float CameraSensitivityY { get; set; } = 1.0f;

        [JsonPropertyName("rumbleEnabled")]
        public bool RumbleEnabled { get; set; } = true;

        [JsonPropertyName("walkTiltThreshold")]
        public float WalkTiltThreshold { get; set; } = 0.55f;

        [JsonPropertyName("gamepadEnabled")]
        public bool GamepadEnabled { get; set; } = true;

        [JsonPropertyName("alwaysEnableGamepad")]
        public bool AlwaysEnableGamepad { get; set; } = false;

        /// <summary>
        /// When on, the first-person view uses its own camera sensitivity below (#306); off (the default), first person
        /// uses the same sensitivity as third person. Inversion is always separate per view, from the Mouse/Cam. rows (#672).
        /// </summary>
        [JsonPropertyName("separateFirstPersonCamera")]
        public bool SeparateFirstPersonCamera { get; set; } = false;

        [JsonPropertyName("firstPersonCameraSensitivityX")]
        public float FirstPersonCameraSensitivityX { get; set; } = 1.0f;

        [JsonPropertyName("firstPersonCameraSensitivityY")]
        public float FirstPersonCameraSensitivityY { get; set; } = 1.0f;

        /// <summary>The right stick's camera sensitivity for the view: the first-person set when it is separate, else the shared one.</summary>
        public CameraAxisSettings Camera(bool firstPerson) => firstPerson && SeparateFirstPersonCamera
            ? new CameraAxisSettings(FirstPersonCameraSensitivityX, FirstPersonCameraSensitivityY)
            : new CameraAxisSettings(CameraSensitivityX, CameraSensitivityY);
    }
}
