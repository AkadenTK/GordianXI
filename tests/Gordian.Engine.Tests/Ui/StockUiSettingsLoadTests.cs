// tests/Gordian.Engine.Tests/Ui/StockUiSettingsLoadTests.cs
using System;
using System.IO;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Ui
{
    /// <summary>An unreadable character settings file is set aside before the defaults can be saved over it (#672).</summary>
    public sealed class StockUiSettingsLoadTests
    {
        [Fact]
        public void LoadOrDefault_KeepsAnUnreadableFileAsBad_AndUsesTheDefaults()
        {
            string path = Path.Combine(Path.GetTempPath(), $"gordian_ui_settings_{Guid.NewGuid():N}.json");
            string bad = path + ".bad";
            const string Broken = "{ \"values\": { \"ThirdPersonInvertY\": 1, ";
            try
            {
                File.WriteAllText(path, Broken);
                var settings = StockUiSettings.LoadOrDefault(path);
                Assert.False(settings.HasValue(StockUiSettingKey.ThirdPersonInvertY));
                Assert.Equal(Broken, File.ReadAllText(bad));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
                if (File.Exists(bad)) File.Delete(bad);
            }
        }

        [Fact]
        public void LoadOrDefault_LeavesNoBadFile_ForAReadableOrMissingFile()
        {
            string path = Path.Combine(Path.GetTempPath(), $"gordian_ui_settings_{Guid.NewGuid():N}.json");
            try
            {
                StockUiSettings.LoadOrDefault(path);
                var settings = new StockUiSettings();
                settings.SetValue(StockUiSettingKey.ThirdPersonInvertY, 1);
                settings.SaveToFile(path);
                Assert.Equal(1, StockUiSettings.LoadOrDefault(path).GetValue(StockUiSettingKey.ThirdPersonInvertY));
                Assert.False(File.Exists(path + ".bad"));
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
