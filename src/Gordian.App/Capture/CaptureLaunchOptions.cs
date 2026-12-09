// src/Gordian.App/Capture/CaptureLaunchOptions.cs
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Gordian.Engine.Capture;

namespace Gordian.App.Capture
{
    /// <summary>
    /// The cutscene capture mode's launch arguments (<c>docs/events/capture-mode.md</c>). A hidden test mode: no setting or
    /// settings page turns it on, only <c>--capture</c> on the command line.
    /// <list type="bullet">
    /// <item><c>--capture</c>: capture mode on, armed.</item>
    /// <item><c>--capture-out DIR</c>: where run directories go (default <c>captures</c> in the data folder).</item>
    /// <item><c>--capture-ffmpeg PATH</c>: the encoder (default <c>ffmpeg</c> on the PATH).</item>
    /// <item><c>--capture-mode gated|hold:N|manual</c>, <c>--capture-hold N</c>, <c>--capture-choices 2,1</c>,
    /// <c>--capture-stamp on|off</c>, <c>--capture-pre S</c>, <c>--capture-post S</c>, <c>--capture-grace S</c>,
    /// <c>--capture-arm on|off</c>.</item>
    /// <item><c>--capture-lossless</c>: lossless FFV1 video instead of the near-lossless H.264 default.</item>
    /// </list>
    /// Other arguments are left alone; a capture option without <c>--capture</c> does nothing.
    /// </summary>
    public sealed record CaptureLaunchOptions(bool Enabled, string? OutputDirectory, string FfmpegPath, IReadOnlyList<string> Errors)
    {
        /// <summary>The options this process started with.</summary>
        public static CaptureLaunchOptions Current { get; set; } = new(false, null, "ffmpeg", Array.Empty<string>());

        /// <summary>Applies the mode, hold, choices, stamp, arming and window options to the capture's settings.</summary>
        public Action<CaptureSettings> ApplyTo { get; init; } = _ => { };

        /// <summary>Reads the options from the process arguments.</summary>
        public static CaptureLaunchOptions Parse(string[] args)
        {
            ArgumentNullException.ThrowIfNull(args);
            bool enabled = false;
            string? output = null;
            string ffmpeg = "ffmpeg";
            var errors = new List<string>();
            var steps = new List<Action<CaptureSettings>>();
            for (int i = 0; i < args.Length; i++)
            {
                string name = args[i].ToLowerInvariant();
                if (name == "--capture")
                {
                    enabled = true;
                    continue;
                }
                if (name == "--capture-lossless")
                {
                    steps.Add(s => s.Lossless = true);
                    continue;
                }
                if (!name.StartsWith("--capture-", StringComparison.Ordinal)) continue;
                if (i + 1 >= args.Length)
                {
                    errors.Add($"{args[i]} needs a value.");
                    continue;
                }
                string value = args[++i];
                switch (name)
                {
                    case "--capture-out":
                        output = value;
                        break;
                    case "--capture-ffmpeg":
                        ffmpeg = value;
                        break;
                    case "--capture-mode" when CaptureSettings.TryParseMode(value, out var mode, out int hold):
                        steps.Add(s => s.SetMode(mode, hold));
                        break;
                    case "--capture-hold" when int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int frames):
                        steps.Add(s => s.HoldFrames = frames);
                        break;
                    case "--capture-choices" when CaptureSettings.TryParseChoices(value, out var answers):
                        steps.Add(s => s.SetChoices(answers));
                        break;
                    case "--capture-stamp" when value.ToLowerInvariant() is "on" or "off":
                        bool stamp = value.Equals("on", StringComparison.OrdinalIgnoreCase);
                        steps.Add(s => s.Stamp = stamp);
                        break;
                    case "--capture-arm" when value.ToLowerInvariant() is "on" or "off":
                        bool armed = value.Equals("on", StringComparison.OrdinalIgnoreCase);
                        steps.Add(s => s.Armed = armed);
                        break;
                    case "--capture-pre" or "--capture-post" or "--capture-grace"
                        when double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds) && seconds >= 0:
                        if (name == "--capture-pre") steps.Add(s => s.PreSeconds = seconds);
                        else if (name == "--capture-post") steps.Add(s => s.PostSeconds = seconds);
                        else steps.Add(s => s.GraceSeconds = seconds);
                        break;
                    default:
                        errors.Add($"{args[i - 1]} {value}: not understood.");
                        break;
                }
            }
            return new CaptureLaunchOptions(enabled, output, ffmpeg, errors)
            {
                ApplyTo = settings =>
                {
                    foreach (var step in steps) step(settings);
                },
            };
        }

        /// <summary>The run directories' folder: <see cref="OutputDirectory"/>, else <c>captures</c> under <paramref name="dataRoot"/>.</summary>
        public string ResolveOutputDirectory(string dataRoot) =>
            Path.GetFullPath(OutputDirectory ?? Path.Combine(dataRoot, "captures"));
    }
}
