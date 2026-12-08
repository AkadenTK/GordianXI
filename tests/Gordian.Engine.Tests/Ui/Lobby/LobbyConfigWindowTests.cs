// tests/Gordian.Engine.Tests/Ui/Lobby/LobbyConfigWindowTests.cs
using System.Collections.Generic;
using System.IO;
using Gordian.Core.Resources.Tables;
using Gordian.Tests.Shared;
using Gordian.Engine.Ui.Lobby;
using Xunit;
using static Gordian.Engine.Tests.Ui.LobbyControllerTests;

namespace Gordian.Engine.Tests.Ui.Lobby
{
    /// <summary>
    /// The title menu's Config window (#554), driven as the retail client under Ashita drives it (2026-12-08): choices apply
    /// on Confirm, a slider is adjusted between two Confirms, Cancel closes the window.
    /// </summary>
    public class LobbyConfigWindowTests
    {
        private static LobbyController OpenConfig(List<LobbyConfig> changes, LobbyConfig? config = null)
        {
            var lobby = new LobbyController(Backend(Character(1, "Knot")), null, null, showLicence: false, config);
            lobby.ConfigChanged += changes.Add;
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down);
            Assert.Equal(LobbyController.ConfigButton, lobby.MainMenu!.SelectedButtonId);
            lobby.HandleInput(LobbyInput.Confirm);
            return lobby;
        }

        [Fact]
        public void Config_OpensTheWindow_OnTheChosenTitleMusic()
        {
            var lobby = OpenConfig(new(), new LobbyConfig { TitleMusic = LobbyTitleMusic.Unity });

            Assert.NotNull(lobby.ConfigWindow);
            Assert.Same(lobby.ConfigWindow, lobby.ActiveMenu);
            Assert.Equal(LobbyController.MusicButton(LobbyTitleMusic.Unity), lobby.ConfigWindow!.SelectedButtonId);
            Assert.Equal(8, lobby.ConfigWindow.SelectedButtonId); // song 2
        }

        [Fact]
        public void TitleMusic_FollowsTheIconsLeftToRight_AndConfirmChoosesIt()
        {
            var changes = new List<LobbyConfig>();
            var lobby = OpenConfig(changes);
            var order = new List<LobbyTitleMusic?>();
            for (int i = 0; i < 8; i++)
            {
                order.Add(LobbyController.MusicOf(lobby.ConfigWindow!.SelectedButtonId));
                lobby.HandleInput(LobbyInput.Right);
            }

            Assert.Equal(new LobbyTitleMusic?[]
            {
                LobbyTitleMusic.Latest, LobbyTitleMusic.VanadielMarch, LobbyTitleMusic.Unity, LobbyTitleMusic.VanadielMarch4,
                LobbyTitleMusic.WingsOfTheGoddess, LobbyTitleMusic.ANewDirection, LobbyTitleMusic.WeAreVanadiel, LobbyTitleMusic.Random,
            }, order);

            lobby.HandleInput(LobbyInput.Left); // the globe
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(LobbyTitleMusic.Random, lobby.Config.TitleMusic);
            Assert.True(lobby.IsChosen(LobbyController.ConfigMusicRandom));
            Assert.False(lobby.IsChosen(LobbyController.ConfigMusicLatest));
            Assert.Single(changes);
        }

        [Fact]
        public void VolumeSlider_MovesOnlyWhileAdjusting_OneStepAPress()
        {
            var changes = new List<LobbyConfig>();
            var lobby = OpenConfig(changes, new LobbyConfig { Volume = 50 });
            lobby.HandleInput(LobbyInput.Down); // the volume slider

            lobby.HandleInput(LobbyInput.Left);
            Assert.Equal(50, lobby.Config.Volume); // not adjusting: the cursor stays (the slider links to itself)

            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(LobbyController.ConfigVolumeSlider, lobby.AdjustingSlider);
            lobby.HandleInput(LobbyInput.Left);
            lobby.HandleInput(LobbyInput.Left);
            lobby.HandleInput(LobbyInput.Down); // ignored while adjusting
            Assert.Equal(48, lobby.Config.Volume);
            Assert.Equal(LobbyController.ConfigVolumeSlider, lobby.ConfigWindow!.SelectedButtonId);

            lobby.HandleInput(LobbyInput.Cancel); // stops adjusting and keeps the value, as retail's Escape does
            Assert.Equal(0, lobby.AdjustingSlider);
            Assert.Equal(48, lobby.Config.Volume);
            Assert.NotNull(lobby.ConfigWindow);
            Assert.Equal(0.48f, lobby.SliderFraction(LobbyController.ConfigVolumeSlider), 3);
        }

        [Fact]
        public void VolumeSlider_StopsAtItsEnds()
        {
            var lobby = OpenConfig(new(), new LobbyConfig { Volume = 99 });
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Confirm);
            for (int i = 0; i < 5; i++) lobby.HandleInput(LobbyInput.Right);

            Assert.Equal(LobbyConfig.VolumeMax, lobby.Config.Volume);
        }

        [Fact]
        public void AspectSlider_StartsFromTheWindowsShape_AndStepsThroughRetailsSixStops()
        {
            var lobby = OpenConfig(new());
            lobby.SurfaceAspect = 1920f / 1080f;
            Assert.Null(lobby.Config.BackgroundAspect);
            Assert.Equal(LobbyBackgroundAspect.Ratio16x9, lobby.ShownAspect);
            Assert.Equal(0.6f, lobby.SliderFraction(LobbyController.ConfigAspectSlider), 3);

            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down);
            Assert.Equal(LobbyController.ConfigAspectSlider, lobby.ConfigWindow!.SelectedButtonId);
            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Left);
            Assert.Equal(LobbyBackgroundAspect.Ratio15x10, lobby.Config.BackgroundAspect);
            for (int i = 0; i < 9; i++) lobby.HandleInput(LobbyInput.Right);
            Assert.Equal(LobbyBackgroundAspect.Ratio5x4, lobby.Config.BackgroundAspect);
            Assert.Equal("(5:4)", LobbyConfig.Label(lobby.ShownAspect));
            Assert.Equal(1f, lobby.SliderFraction(LobbyController.ConfigAspectSlider));
        }

        [Fact]
        public void LogoutDestination_AndCancelClosesTheWindow_BackOnConfig()
        {
            var lobby = OpenConfig(new());
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down); // Title Screen
            lobby.HandleInput(LobbyInput.Right); // Select Character
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(LobbyLogoutDestination.CharacterSelect, lobby.Config.LogoutDestination);
            Assert.True(lobby.IsChosen(LobbyController.ConfigLogoutToCharacterSelect));

            lobby.HandleInput(LobbyInput.Cancel);
            Assert.Null(lobby.ConfigWindow);
            Assert.Same(lobby.MainMenu, lobby.ActiveMenu);
            Assert.Equal(LobbyController.ConfigButton, lobby.MainMenu!.SelectedButtonId);
        }

        [Fact]
        public void GamepadSettings_AsksTheApp()
        {
            var lobby = OpenConfig(new());
            int asked = 0;
            lobby.GamepadSettingsRequested += () => asked++;
            lobby.HandleInput(LobbyInput.Up); // from the icons up to Gamepad Settings
            Assert.Equal(LobbyController.ConfigGamepad, lobby.ConfigWindow!.SelectedButtonId);
            lobby.HandleInput(LobbyInput.Confirm);

            Assert.Equal(1, asked);
            Assert.NotNull(lobby.ConfigWindow);
        }

        [Fact]
        public void MouseOnASlider_SetsItThere()
        {
            var lobby = OpenConfig(new());
            lobby.SetSlider(lobby.ConfigWindow!, LobbyController.ConfigVolumeSlider, 0.25f);
            lobby.SetSlider(lobby.ConfigWindow!, LobbyController.ConfigAspectSlider, 0.05f);

            Assert.Equal(25, lobby.Config.Volume);
            Assert.Equal(LobbyBackgroundAspect.Ratio4x3, lobby.Config.BackgroundAspect);
        }

        /// <summary>Which ROM/97/36 row each button's help line is, from a synthetic table (row n reads "row n").</summary>
        [Fact]
        public void HelpBar_PicksEachButtonsRow()
        {
            var rows = new string[271];
            for (int i = 0; i < rows.Length; i++) rows[i] = $"row {i}";
            byte[] options = XiStringFileBuilder.Build(rows);
            var text = LobbyTextTables.Load(path => path == LobbyTextTables.OptionsTablePath ? options : null);
            var lobby = new LobbyController(Backend(Character(1, "Knot")), null, text, showLicence: false);
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down);
            Assert.Equal("row 244", lobby.HelpText);
            lobby.HandleInput(LobbyInput.Confirm);

            var seen = new List<string>();
            for (int i = 0; i < 8; i++)
            {
                seen.Add(lobby.HelpText);
                lobby.HandleInput(LobbyInput.Right);
            }
            Assert.Equal(new[] { "row 251", "row 252", "row 253", "row 254", "row 255", "row 256", "row 270", "row 257" }, seen);
            var below = new List<string>();
            for (int i = 0; i < 4; i++)
            {
                lobby.HandleInput(LobbyInput.Down);
                below.Add(lobby.HelpText);
            }
            Assert.Equal(new[] { "row 245", "row 246", "row 248", string.Empty }, below); // volume, Title Screen, aspect, Gamepad
        }

        /// <summary>The help bar names each button's retail line (ROM/97/36), none for Gamepad Settings.</summary>
        [Fact]
        public void HelpBar_ShowsTheButtonsRetailLine()
        {
            string dir = RetailData.SkipIfMissing();
            var text = LobbyTextTables.Load(path => File.Exists(Path.Combine(dir, path)) ? File.ReadAllBytes(Path.Combine(dir, path)) : null);
            var lobby = new LobbyController(Backend(Character(1, "Knot")), null, text, showLicence: false);
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down);
            Assert.Equal("Change the game's options.", lobby.HelpText);
            lobby.HandleInput(LobbyInput.Confirm);

            var lines = new List<string>();
            for (int i = 0; i < 8; i++)
            {
                lines.Add(lobby.HelpText);
                lobby.HandleInput(LobbyInput.Right);
            }
            Assert.StartsWith("Set title music as the title song for the most recent version", lines[0]);
            Assert.Equal("Set title music as \"Vana'diel March\" from the base game and Rise of the Zilart.", lines[1]);
            Assert.Equal("Set title music as \"Unity\" from Chains of Promathia.", lines[2]);
            Assert.Equal("Set title music as \"A New Direction\" from Seekers of Adoulin.", lines[5]);
            Assert.Equal("Set title music as \"We Are Vana'diel\".", lines[6]);
            Assert.StartsWith("Set title music at random", lines[7]);

            lobby.HandleInput(LobbyInput.Down);
            Assert.Equal("Adjust the volume of the title screen music and sound effects.", lobby.HelpText);
            lobby.HandleInput(LobbyInput.Down);
            Assert.Equal("Set the game to return to the title screen upon logging out.", lobby.HelpText);
            lobby.HandleInput(LobbyInput.Down);
            Assert.StartsWith("Adjust the background screen proportions", lobby.HelpText);
            lobby.HandleInput(LobbyInput.Down);
            Assert.Equal(LobbyController.ConfigGamepad, lobby.ConfigWindow!.SelectedButtonId);
            Assert.Equal(string.Empty, lobby.HelpText);
        }

        [Fact]
        public void HoverWhileAdjusting_LeavesTheCursorOnTheSlider()
        {
            var lobby = OpenConfig(new());
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Confirm);

            lobby.PointAt(lobby.ConfigWindow!, LobbyController.ConfigLogoutToTitle);

            Assert.Equal(LobbyController.ConfigVolumeSlider, lobby.ConfigWindow!.SelectedButtonId);
            Assert.Equal(LobbyController.ConfigVolumeSlider, lobby.AdjustingSlider);
        }

        [Fact]
        public void ConfigChanged_IsRaisedOutsideTheLock()
        {
            var lobby = OpenConfig(new());
            bool held = true;
            lobby.ConfigChanged += _ => held = System.Threading.Monitor.IsEntered(lobby.SyncRoot);
            lobby.HandleInput(LobbyInput.Right);
            lobby.HandleInput(LobbyInput.Confirm); // song 1

            Assert.False(held);
            Assert.Equal(LobbyTitleMusic.VanadielMarch, lobby.Config.TitleMusic);
        }

        [Fact]
        public void ClickWhileAdjusting_ActsOnTheClickedButton()
        {
            var lobby = OpenConfig(new());
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(LobbyController.ConfigVolumeSlider, lobby.AdjustingSlider);

            lobby.Activate(lobby.ConfigWindow!, LobbyController.MusicButton(LobbyTitleMusic.Unity));

            Assert.Equal(0, lobby.AdjustingSlider);
            Assert.Equal(LobbyTitleMusic.Unity, lobby.Config.TitleMusic);
        }

        [Fact]
        public void AfterALogout_TheCharacterSelectDestination_OpensTheList()
        {
            var config = new LobbyConfig { LogoutDestination = LobbyLogoutDestination.CharacterSelect };

            var returned = new LobbyController(Backend(Character(2, "Knot")), null, null, showLicence: false, config, afterLogout: true);
            var fresh = new LobbyController(Backend(Character(2, "Knot")), null, null, showLicence: false, config);
            var titleDestination = new LobbyController(Backend(Character(2, "Knot")), null, null, showLicence: false, new LobbyConfig(), afterLogout: true);
            var noCharacter = new LobbyController(Backend(Free(1)), null, null, showLicence: false, config, afterLogout: true);

            Assert.Equal(LobbyScreen.CharacterList, returned.Screen);
            Assert.Equal(2, returned.CharacterList!.SelectedButtonId);
            Assert.Equal(LobbyScreen.MainMenu, fresh.Screen);
            Assert.Equal(LobbyScreen.MainMenu, titleDestination.Screen);
            Assert.Equal(LobbyScreen.MainMenu, noCharacter.Screen);
        }
    }
}
