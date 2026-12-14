// tests/Gordian.App.Tests/Audio/VolumeMixTests.cs
using System.Linq;
using Gordian.App.Audio;
using Xunit;

namespace Gordian.App.Tests.Audio
{
    /// <summary>The config page sliders to mixer buses (#44).</summary>
    public class VolumeMixTests
    {
        [Fact]
        public void MusicSliderDrivesMusic_EffectsSliderDrivesTheRest()
        {
            var gains = VolumeMix.CategoryGains(50, 20).ToDictionary(g => g.Category, g => g.Gain);
            Assert.Equal(0.5f * VolumeMix.MusicLevel, gains[AudioCategory.Music]);
            Assert.Equal(0.2f, gains[AudioCategory.Effects]);
            Assert.Equal(0.2f, gains[AudioCategory.System]);
            Assert.Equal(0.2f, gains[AudioCategory.Zone]);
        }

        /// <summary>#1190: at slider Max the Music bus and the centred pan together put music 5.4 dB under its file.</summary>
        [Fact]
        public void MusicAtSliderMax_PlaysFivePointFourDecibelsUnderTheFile()
        {
            var gains = VolumeMix.CategoryGains(VolumeMix.SliderMax, VolumeMix.SliderMax).ToDictionary(g => g.Category, g => g.Gain);
            float level = gains[AudioCategory.Music] * AudioMixer.PanGains(0f).Left;
            Assert.Equal(-5.4f, 20f * System.MathF.Log10(level), 1);
            Assert.Equal(1f, gains[AudioCategory.Zone]);
        }

        [Fact]
        public void SliderGain_Clamps()
        {
            Assert.Equal(0f, VolumeMix.SliderGain(-5));
            Assert.Equal(1f, VolumeMix.SliderGain(150));
        }
    }
}
