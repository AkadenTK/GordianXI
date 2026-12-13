// src/Gordian.App/Audio/VolumeMix.cs
using System;
using System.Collections.Generic;

namespace Gordian.App.Audio
{
    /// <summary>
    /// Maps the config page's two volume sliders (<c>StockUiSettingKey.MusicVolume</c> and <c>SoundEffectsVolume</c>,
    /// 0-100, stored per character in <c>CharConfig/&lt;server&gt;/&lt;world&gt;/&lt;character&gt;/ui_settings.json</c>) to the mixer buses.
    /// </summary>
    public static class VolumeMix
    {
        /// <summary>The slider maximum.</summary>
        public const int SliderMax = 100;

        /// <summary>A slider value as a linear gain (provisional: retail's curve is not measured).</summary>
        public static float SliderGain(int value) => Math.Clamp(value, 0, SliderMax) / (float)SliderMax;

        /// <summary>
        /// The Music bus' level at the slider's maximum, in dB (#1190). Retail plays zone music 5.4 dB under the track
        /// file with its Music slider at Max (track 108, West Sarutabaruta, retail client under Ashita on local LSB,
        /// 2026-12-12: 8 of 8 two-second chunks at -5.2 to -5.6 dB). The centred pan takes 3.0 dB of that
        /// (<see cref="AudioMixer.PanGains"/>, #1054); this is the rest.
        /// </summary>
        public const float MusicLevelDecibels = -2.4f;

        /// <summary><see cref="MusicLevelDecibels"/> as a linear gain.</summary>
        public static readonly float MusicLevel = MathF.Pow(10f, MusicLevelDecibels / 20f);

        /// <summary>The gain of every bus for the two sliders.</summary>
        public static IEnumerable<(AudioCategory Category, float Gain)> CategoryGains(int musicSlider, int effectsSlider)
        {
            float effects = SliderGain(effectsSlider);
            yield return (AudioCategory.Music, SliderGain(musicSlider) * MusicLevel);
            yield return (AudioCategory.Effects, effects);
            yield return (AudioCategory.System, effects);
            yield return (AudioCategory.Zone, effects);
            yield return (AudioCategory.Notification, effects);
        }
    }
}
