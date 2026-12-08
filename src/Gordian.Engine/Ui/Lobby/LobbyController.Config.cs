// src/Gordian.Engine/Ui/Lobby/LobbyController.Config.cs
using System;
using System.Collections.Generic;
using Gordian.Core.Resources.Tables;
using Gordian.Core.Resources.Ui;

namespace Gordian.Engine.Ui.Lobby
{
    /// <summary>
    /// The title menu's Config window (#554): <c>lobycwin</c>, the PC variant (<c>lobyc360</c> is the Xbox 360's, without
    /// song 6 and Gamepad Settings). Its buttons: 5 and 7-12 and 6 the Title Music icons (the orb, songs 1-6, the globe),
    /// 1 the Title Music and Sound Effects Volume slider, 2 / 3 the Logout Destination (Title Screen / Select Character),
    /// 4 the Background Aspect Ratio slider and 13 Gamepad Settings.
    /// <para>
    /// Input, as the retail client under Ashita does it (2026-12-08): the cursor follows the authored links; Confirm on an
    /// icon or a destination chooses it at once (the music changes); Confirm on a slider starts adjusting it, left / right
    /// then move it a step (the volume 1 of 100, the aspect ratio one of its six stops) and Confirm or Cancel stops, keeping
    /// the value; Cancel closes the window with the cursor back on Config. Every change applies and is kept at once
    /// (<see cref="ConfigChanged"/>).
    /// </para>
    /// </summary>
    public sealed partial class LobbyController
    {
        public const string ConfigMenuName = "lobycwin";

        /// <summary>lobycwin ButtonIds.</summary>
        public const int ConfigVolumeSlider = 1, ConfigLogoutToTitle = 2, ConfigLogoutToCharacterSelect = 3, ConfigAspectSlider = 4,
            ConfigMusicLatest = 5, ConfigMusicRandom = 6, ConfigMusicSong1 = 7, ConfigMusicSong6 = 12, ConfigGamepad = 13;

        /// <summary>The lobby Config window's settings.</summary>
        public LobbyConfig Config { get; private set; } = new();

        /// <summary>The Config window while it is open over the title menu.</summary>
        public LobbyMenu? ConfigWindow { get; private set; }

        /// <summary>The slider being adjusted (<see cref="ConfigVolumeSlider"/> or <see cref="ConfigAspectSlider"/>), or 0.</summary>
        public int AdjustingSlider { get; private set; }

        /// <summary>
        /// The viewport's width over height, set by the App as it draws: before an aspect ratio is chosen the slider shows
        /// the stop nearest it, and adjusting starts from there.
        /// </summary>
        public float SurfaceAspect { get; set; } = 16f / 9f;

        /// <summary>
        /// Raised when a Config setting changes: apply it and keep it. Raised after <see cref="SyncRoot"/> is let go, so a
        /// handler that writes the settings file never holds up the renderer, which takes that lock every frame.
        /// </summary>
        public event Action<LobbyConfig>? ConfigChanged;

        /// <summary>Raised when Gamepad Settings is chosen: the App shows its own gamepad assignments.</summary>
        public event Action? GamepadSettingsRequested;

        /// <summary>The aspect ratio stop the slider shows.</summary>
        public LobbyBackgroundAspect ShownAspect => Config.BackgroundAspect ?? LobbyConfig.Nearest(SurfaceAspect);

        /// <summary>A slider's fill, 0-1 (0 for any other button).</summary>
        public float SliderFraction(int buttonId) => buttonId switch
        {
            ConfigVolumeSlider => Config.Volume / (float)LobbyConfig.VolumeMax,
            ConfigAspectSlider => (int)ShownAspect / (float)AspectStops,
            _ => 0f,
        };

        /// <summary>The highest aspect ratio stop (the slider has this many steps).</summary>
        private static readonly int AspectStops = Enum.GetValues<LobbyBackgroundAspect>().Length - 1;

        /// <summary>The icon button of a Title Music choice.</summary>
        public static int MusicButton(LobbyTitleMusic music) => music switch
        {
            LobbyTitleMusic.Latest => ConfigMusicLatest,
            LobbyTitleMusic.Random => ConfigMusicRandom,
            _ => ConfigMusicSong1 + (int)music - (int)LobbyTitleMusic.VanadielMarch,
        };

        /// <summary>The Title Music choice of an icon button, or null for another button.</summary>
        public static LobbyTitleMusic? MusicOf(int buttonId) => buttonId switch
        {
            ConfigMusicLatest => LobbyTitleMusic.Latest,
            ConfigMusicRandom => LobbyTitleMusic.Random,
            >= ConfigMusicSong1 and <= ConfigMusicSong6 => (LobbyTitleMusic)((int)LobbyTitleMusic.VanadielMarch + buttonId - ConfigMusicSong1),
            _ => null,
        };

        /// <summary>The button that shows the chosen value of its row (the red underline), for the icons and the destinations.</summary>
        public bool IsChosen(int buttonId) =>
            MusicOf(buttonId) is { } music ? music == Config.TitleMusic
            : buttonId == ConfigLogoutToTitle ? Config.LogoutDestination == LobbyLogoutDestination.TitleScreen
            : buttonId == ConfigLogoutToCharacterSelect && Config.LogoutDestination == LobbyLogoutDestination.CharacterSelect;

        private void OpenConfig()
        {
            ConfigWindow = Menu(ConfigMenuName, MusicButton(Config.TitleMusic));
            AdjustingSlider = 0;
            UpdateHelp();
        }

        private void CloseConfig()
        {
            ConfigWindow = null;
            AdjustingSlider = 0;
            UpdateHelp();
        }

        private void HandleConfig(LobbyInput input)
        {
            var menu = ConfigWindow!;
            if (AdjustingSlider != 0)
            {
                switch (input)
                {
                    case LobbyInput.Left: StepSlider(AdjustingSlider, -1); break;
                    case LobbyInput.Right: StepSlider(AdjustingSlider, +1); break;
                    case LobbyInput.Confirm:
                    case LobbyInput.Cancel: AdjustingSlider = 0; break;
                }
                return;
            }
            switch (input)
            {
                case LobbyInput.Up:
                case LobbyInput.Down:
                case LobbyInput.Left:
                case LobbyInput.Right:
                    Navigate(menu, input, id => menu.Definition.FindButton(id) != null);
                    UpdateHelp();
                    break;
                case LobbyInput.Cancel:
                    CloseConfig();
                    break;
                case LobbyInput.Confirm:
                    int button = menu.SelectedButtonId;
                    if (MusicOf(button) is { } music) SetConfig(Config with { TitleMusic = music });
                    else if (button == ConfigLogoutToTitle) SetConfig(Config with { LogoutDestination = LobbyLogoutDestination.TitleScreen });
                    else if (button == ConfigLogoutToCharacterSelect) SetConfig(Config with { LogoutDestination = LobbyLogoutDestination.CharacterSelect });
                    else if (button is ConfigVolumeSlider or ConfigAspectSlider) AdjustingSlider = button;
                    else if (button == ConfigGamepad) GamepadSettingsRequested?.Invoke();
                    break;
            }
        }

        private void StepSlider(int slider, int step)
        {
            if (slider == ConfigVolumeSlider)
            {
                SetConfig(Config with { Volume = Math.Clamp(Config.Volume + step, 0, LobbyConfig.VolumeMax) });
            }
            else
            {
                int stop = Math.Clamp((int)ShownAspect + step, 0, AspectStops);
                SetConfig(Config with { BackgroundAspect = (LobbyBackgroundAspect)stop });
            }
        }

        /// <summary>
        /// A click on a slider of the Config window (the mouse, which retail's capture did not cover): sets it to the
        /// clicked place, <paramref name="fraction"/> 0 at its left end and 1 at its right.
        /// </summary>
        public void SetSlider(LobbyMenu menu, int buttonId, float fraction)
        {
            lock (SyncRoot)
            {
                if (IsBusy || Prompt != null || !ReferenceEquals(menu, ConfigWindow)) return;
                fraction = Math.Clamp(fraction, 0f, 1f);
                menu.SelectedButtonId = buttonId;
                AdjustingSlider = 0;
                if (buttonId == ConfigVolumeSlider) SetConfig(Config with { Volume = (int)MathF.Round(fraction * LobbyConfig.VolumeMax) });
                else if (buttonId == ConfigAspectSlider) SetConfig(Config with { BackgroundAspect = (LobbyBackgroundAspect)(int)MathF.Round(fraction * AspectStops) });
                UpdateHelp();
                Touch();
            }
            RaiseConfigChanged();
        }

        private bool _configChanged;

        /// <summary>Records a new setting; <see cref="ConfigChanged"/> is raised once the input's lock is let go.</summary>
        private void SetConfig(LobbyConfig config)
        {
            if (config == Config) return;
            Config = config;
            _configChanged = true;
        }

        /// <summary>Raises <see cref="ConfigChanged"/> for a change the last input made (called outside <see cref="SyncRoot"/>).</summary>
        private void RaiseConfigChanged()
        {
            LobbyConfig config;
            lock (SyncRoot)
            {
                if (!_configChanged) return;
                _configChanged = false;
                config = Config;
            }
            ConfigChanged?.Invoke(config);
        }

        /// <summary>The help line of the Config window's selected button (ROM/97/36); -1 for none (Gamepad Settings).</summary>
        private int ConfigHelpLine(int buttonId) => buttonId switch
        {
            ConfigVolumeSlider => LobbyTextTables.HelpVolume,
            ConfigLogoutToTitle => LobbyTextTables.HelpLogoutToTitle,
            ConfigLogoutToCharacterSelect => LobbyTextTables.HelpLogoutToCharacterSelect,
            ConfigAspectSlider => LobbyTextTables.HelpBackgroundAspect,
            ConfigMusicSong6 => LobbyTextTables.HelpTitleMusicSong6,
            _ when MusicOf(buttonId) is { } music => music == LobbyTitleMusic.Random
                ? LobbyTextTables.HelpTitleMusicRandom
                : LobbyTextTables.HelpTitleMusicLatest + (int)music,
            _ => -1,
        };

        /// <summary>lobycwin's buttons at the DAT's places and links, for tests without the game data.</summary>
        private static void AddConfigFallbackButtons(List<UiMenuButton> buttons)
        {
            // The icons in screen order: the orb (5), songs 1-6 (7-12), the globe (6).
            int[] icons = { ConfigMusicLatest, 7, 8, 9, 10, 11, ConfigMusicSong6, ConfigMusicRandom };
            for (int i = 0; i < icons.Length; i++)
            {
                buttons.Add(new UiMenuButton
                {
                    ButtonId = (short)icons[i], X = (short)(62 + 28 * i), Y = 38, Width = 16, Height = 16,
                    NavUp = ConfigGamepad, NavDown = ConfigVolumeSlider,
                    NavLeft = (sbyte)icons[(i + icons.Length - 1) % icons.Length], NavRight = (sbyte)icons[(i + 1) % icons.Length],
                });
            }
            buttons.Add(new UiMenuButton { ButtonId = 1, X = 72, Y = 78, Width = 192, Height = 16, NavUp = 5, NavDown = 2, NavLeft = 1, NavRight = 1 });
            buttons.Add(new UiMenuButton { ButtonId = 2, X = 62, Y = 115, Width = 88, Height = 16, NavUp = 1, NavDown = 4, NavLeft = 3, NavRight = 3 });
            buttons.Add(new UiMenuButton { ButtonId = 3, X = 174, Y = 115, Width = 88, Height = 16, NavUp = 1, NavDown = 4, NavLeft = 2, NavRight = 2 });
            buttons.Add(new UiMenuButton { ButtonId = 4, X = 72, Y = 154, Width = 192, Height = 16, NavUp = 2, NavDown = 13, NavLeft = 4, NavRight = 4 });
            buttons.Add(new UiMenuButton { ButtonId = 13, X = 62, Y = 191, Width = 88, Height = 16, NavUp = 4, NavDown = 5, NavLeft = 13, NavRight = 13 });
        }
    }
}
