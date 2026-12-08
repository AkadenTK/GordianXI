// tests/Gordian.App.Tests/Services/LobbySettingsStoreTests.cs
using System;
using System.IO;
using Gordian.App.Audio;
using Gordian.App.Services;
using Gordian.Engine.Ui.Lobby;
using Xunit;

namespace Gordian.App.Tests.Services
{
    /// <summary>The lobby Config window's settings store (#554): a change is applied to the title music and saved at once.</summary>
    [Collection(LobbySettingsStoreCollection.Name)]
    public sealed class LobbySettingsStoreTests : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "GordianXI.LobbySettings." + Guid.NewGuid().ToString("N"));
        private readonly string _previousPath = LobbySettingsStore.SettingsPath;
        private readonly LobbyConfig _previous = LobbySettingsStore.Current;

        public LobbySettingsStoreTests()
        {
            Directory.CreateDirectory(_folder);
            LobbySettingsStore.SettingsPath = Path.Combine(_folder, AppSettings.FileName);
        }

        public void Dispose()
        {
            LobbySettingsStore.SettingsPath = _previousPath;
            LobbySettingsStore.Initialize(_previous);
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }

        [Fact]
        public void Update_AppliesTheNormalizedSettings_AndSavesThem()
        {
            LobbySettingsStore.Update(new LobbyConfig { TitleMusic = LobbyTitleMusic.Unity, Volume = 250 });

            Assert.Equal(LobbyTitleMusic.Unity, GameAudioService.TitleMusicChoice);
            Assert.Equal(LobbyConfig.VolumeMax, GameAudioService.LobbyVolume);
            Assert.Equal(LobbyConfig.VolumeMax, LobbySettingsStore.Current.Volume);
            Assert.Equal(LobbySettingsStore.Current, AppSettings.Load(LobbySettingsStore.SettingsPath).Settings.Lobby);
        }

        [Fact]
        public void QuickUpdates_LeaveTheLastOneInTheFile()
        {
            for (int volume = 0; volume <= 40; volume++) LobbySettingsStore.Update(new LobbyConfig { Volume = volume });

            Assert.Equal(40, AppSettings.Load(LobbySettingsStore.SettingsPath).Settings.Lobby.Volume);
            Assert.Equal(40, GameAudioService.LobbyVolume);
        }

        [Fact]
        public void Initialize_AppliesWithoutWriting()
        {
            LobbySettingsStore.Initialize(new LobbyConfig { TitleMusic = LobbyTitleMusic.Random, Volume = 12 });

            Assert.Equal(LobbyTitleMusic.Random, GameAudioService.TitleMusicChoice);
            Assert.Equal(12, GameAudioService.LobbyVolume);
            Assert.False(File.Exists(LobbySettingsStore.SettingsPath));
        }
    }

    /// <summary>The store and the audio service's lobby settings are process-wide, so these tests run alone.</summary>
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class LobbySettingsStoreCollection
    {
        public const string Name = "Lobby settings store";
    }
}
