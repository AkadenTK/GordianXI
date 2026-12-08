// src/Gordian.App/Services/LobbySettingsStore.cs
using System;
using System.IO;
using System.Threading.Tasks;
using Gordian.App.Audio;
using Gordian.Core.Diagnostics;
using Gordian.Engine.Ui.Lobby;

namespace Gordian.App.Services
{
    /// <summary>
    /// The lobby Config window's settings for the whole client (#554): loaded with <c>app_settings.json</c> at startup,
    /// handed to every lobby, applied to the title music and its volume, and saved (the <c>lobby</c> section) whenever the
    /// window changes one.
    /// </summary>
    public static class LobbySettingsStore
    {
        private static readonly object SaveLock = new();
        private static LobbyConfig _current = new();
        private static LobbyConfig? _pending;

        /// <summary>The settings now in force.</summary>
        public static LobbyConfig Current => _current;

        /// <summary>The file the settings are saved to (tests point it elsewhere).</summary>
        public static string SettingsPath { get; set; } = AppSettings.DefaultPath;

        /// <summary>Takes the loaded settings at startup and applies them; nothing is written.</summary>
        public static void Initialize(LobbyConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            _current = config.Normalized();
            Apply(_current);
        }

        /// <summary>A change from the Config window: applied now, saved on the thread pool (the latest one wins).</summary>
        public static void Update(LobbyConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            _current = config.Normalized();
            Apply(_current);
            bool start;
            lock (SaveLock)
            {
                start = _pending == null;
                _pending = _current;
            }
            if (start) _ = Task.Run(SavePending);
        }

        private static void Apply(LobbyConfig config)
        {
            GameAudioService.TitleMusicChoice = config.TitleMusic;
            GameAudioService.LobbyVolume = config.Volume;
        }

        /// <summary>Writes the newest pending settings until none is left (a slider held down saves once or twice, not per step).</summary>
        private static void SavePending()
        {
            while (true)
            {
                LobbyConfig? config;
                lock (SaveLock)
                {
                    config = _pending;
                    if (config == null) return;
                }
                try
                {
                    AppSettings.SaveLobby(SettingsPath, config);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    GordianLog.Warn(LogCategories.App, $"Could not save the lobby settings to '{SettingsPath}': {ex.Message}");
                }
                lock (SaveLock)
                {
                    if (ReferenceEquals(_pending, config)) { _pending = null; return; }
                }
            }
        }
    }
}
