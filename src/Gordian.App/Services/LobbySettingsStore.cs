// src/Gordian.App/Services/LobbySettingsStore.cs
using System;
using System.IO;
using Gordian.App.Audio;
using Gordian.Core.Diagnostics;
using Gordian.Engine.Ui.Lobby;

namespace Gordian.App.Services
{
    /// <summary>
    /// The lobby Config window's settings for the whole client (#554): loaded with <c>app_settings.json</c> at startup,
    /// handed to every lobby, applied to the title music and its volume, and saved (the <c>lobby</c> section) whenever the
    /// window changes one, as the character config page saves each change (<c>StockUiSettings</c>).
    /// </summary>
    public static class LobbySettingsStore
    {
        private static LobbyConfig _current = new();

        /// <summary>The settings now in force.</summary>
        public static LobbyConfig Current => _current;

        /// <summary>The file the settings are saved to (<c>LobbySettingsStoreTests</c> point it at a scratch folder).</summary>
        public static string SettingsPath { get; set; } = AppSettings.DefaultPath;

        /// <summary>Takes the settings <c>AppSettings.Load</c> read (and normalised) at startup and applies them; nothing is written.</summary>
        public static void Initialize(LobbyConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            _current = config;
            Apply(_current);
        }

        /// <summary>A change from the Config window: applied and saved now.</summary>
        public static void Update(LobbyConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            // The file's writes are serialised by AppSettings.SaveSection. Only one lobby is open, so changes come from its
            // keyboard, mouse or pad one at a time.
            _current = config; // built by the lobby from in-range values
            Apply(_current);
            try
            {
                AppSettings.SaveLobby(SettingsPath, _current);
                GordianLog.Debug(LogCategories.Lobby, $"Lobby settings changed: {Describe(_current)}.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                GordianLog.Warn(LogCategories.Lobby, $"Could not save the lobby settings to '{SettingsPath}': {ex.Message}.");
            }
        }

        /// <summary>The settings as one log line (the lobby logs them when it opens, so a test's log says what was in force).</summary>
        public static string Describe(LobbyConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);
            return $"title music {config.TitleMusic}, volume {config.Volume}, logout to {config.LogoutDestination}, " +
                $"background aspect {(config.BackgroundAspect is { } aspect ? LobbyConfig.Label(aspect) : "(the window's)")}";
        }

        private static void Apply(LobbyConfig config)
        {
            GameAudioService.TitleMusicChoice = config.TitleMusic;
            GameAudioService.LobbyVolume = config.Volume;
        }
    }
}
