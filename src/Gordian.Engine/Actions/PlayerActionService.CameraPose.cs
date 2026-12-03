// src/Gordian.Engine/Actions/PlayerActionService.CameraPose.cs
// /campose (#766): holds the viewport camera at an exact eye, aim and field of view, for frame-by-frame comparisons with retail.

using System;
using System.Globalization;
using System.Numerics;
using Gordian.Core.Network;
using Gordian.Engine.Graphics;

namespace Gordian.Engine.Actions
{
    public sealed partial class PlayerActionService
    {
        /// <summary>
        /// The character's camera override <c>/campose</c> sets (the locomotion controller's
        /// <see cref="Input.PlayerLocomotionController.CameraOverride"/>, set by the session); null without a character in game.
        /// </summary>
        public CameraPoseOverride? CameraOverride { get; set; }

        internal const string CameraPoseUsage =
            "Usage: /campose look EX EY EZ TX TY TZ [ROLL] | fov DEG | off | get - Holds the camera at eye E looking at T (server coordinates, as !pos), " +
            "rolled ROLL degrees; fov sets its vertical field of view (default 60); off gives the camera back; get logs the view of the next frame drawn.";

        /// <summary>
        /// Handles <c>/campose</c> (#766). <c>look EX EY EZ TX TY TZ [ROLL]</c> holds the camera at eye E looking at T
        /// (server coordinates), rolled ROLL degrees about the line of sight; <c>fov DEG</c> sets the posed camera's vertical
        /// field of view (<see cref="CameraPoseOverride.MinFieldOfViewDegrees"/> to
        /// <see cref="CameraPoseOverride.MaxFieldOfViewDegrees"/>); <c>off</c> lets the camera go; <c>get</c> logs the next
        /// frame's view (<see cref="CameraPoseOverride.Drawn"/>).
        /// </summary>
        public PlayerActionResult ApplyCameraPoseCommand(string args)
        {
            const ChatCommandResultKind Kind = ChatCommandResultKind.CameraPose;
            if (CameraOverride is not { } camera) return PlayerActionResult.Warn("/campose needs a character in game.", Kind);
            var parts = (args ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 0) return PlayerActionResult.Warn(CameraPoseUsage, Kind);

            switch (parts[0].ToLowerInvariant())
            {
                case "look":
                    if (parts.Length is not (7 or 8)) return PlayerActionResult.Warn(CameraPoseUsage, Kind);
                    Span<float> numbers = stackalloc float[7];
                    for (int i = 1; i < parts.Length; i++)
                    {
                        if (!TryParseCameraNumber(parts[i], out numbers[i - 1]))
                            return PlayerActionResult.Warn($"'{parts[i]}' is not a number. {CameraPoseUsage}", Kind);
                    }
                    var eye = new Vector3(numbers[0], numbers[1], numbers[2]);
                    var lookAt = new Vector3(numbers[3], numbers[4], numbers[5]);
                    if (Vector3.DistanceSquared(eye, lookAt) < ViewportCamera.MinViewDistance * ViewportCamera.MinViewDistance)
                        return PlayerActionResult.Warn("The eye and the look-at point must differ.", Kind);
                    var pose = camera.Look(eye, lookAt, numbers[6]);
                    return PlayerActionResult.Ok($"Camera posed: {CameraPoseOverride.Describe(pose)}. /campose off gives it back.", Kind);

                case "fov":
                    if (parts.Length != 2) return PlayerActionResult.Warn(CameraPoseUsage, Kind);
                    if (!TryParseCameraNumber(parts[1], out float degrees)
                        || degrees < CameraPoseOverride.MinFieldOfViewDegrees || degrees > CameraPoseOverride.MaxFieldOfViewDegrees)
                    {
                        return PlayerActionResult.Warn(
                            $"The field of view is {CameraPoseOverride.MinFieldOfViewDegrees:0} to {CameraPoseOverride.MaxFieldOfViewDegrees:0} degrees. {CameraPoseUsage}", Kind);
                    }
                    camera.SetFieldOfView(degrees);
                    return PlayerActionResult.Ok(camera.IsPosed
                        ? $"Camera pose field of view: {degrees.ToString("0.###", CultureInfo.InvariantCulture)} degrees."
                        : $"Camera pose field of view: {degrees.ToString("0.###", CultureInfo.InvariantCulture)} degrees, for the next /campose look.", Kind);

                case "off" when parts.Length == 1:
                    return camera.Clear()
                        ? PlayerActionResult.Ok("Camera pose off.", Kind)
                        : PlayerActionResult.Info("No camera pose is set.", Kind);

                case "get" when parts.Length == 1:
                    camera.RequestReport();
                    return PlayerActionResult.Info("Camera pose: the view of the next frame drawn of this character goes to the log.", Kind);

                default:
                    return PlayerActionResult.Warn(CameraPoseUsage, Kind);
            }
        }

        /// <summary>A finite number in the invariant culture (<c>-392.5</c>, <c>1e3</c>), as <c>!pos</c> prints them.</summary>
        private static bool TryParseCameraNumber(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);
    }
}
