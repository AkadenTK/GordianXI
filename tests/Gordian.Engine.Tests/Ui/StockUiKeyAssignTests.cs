// tests/Gordian.Engine.Tests/Ui/StockUiKeyAssignTests.cs
using System;
using System.Collections.Generic;
using System.Linq;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Input;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Ui
{
    /// <summary>Config -> Misc. 2 -> Key Assignment: the keyboard's key-assignment windows (#337).</summary>
    public class StockUiKeyAssignTests
    {
        private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(16);

        private static UiMenuButton Button(int id, short x, short y, short w, int up, int down) => new()
        {
            ButtonId = (short)id, X = x, Y = y, Width = w, Height = 16, NavUp = (sbyte)up, NavDown = (sbyte)down, NavLeft = (sbyte)id, NavRight = (sbyte)id,
        };

        private static UiMenuDefinition Menu(string name, short width, short height, IEnumerable<UiMenuButton> buttons) => new()
        {
            Name = name,
            Frame = new UiMenuFrame { X = 16, Y = 48, Width = width, Height = height, Anchor = UiAnchor.TopLeft },
            Buttons = buttons.ToList(),
        };

        /// <summary>Misc. 2 with its Movement / Commands / Default buttons, both keyboard windows (fourteen rows) and yes/no.</summary>
        private static (StockUiMenuController Menus, InputProfileHub Hub) Controller()
        {
            var hub = new InputProfileHub(InputProfile.CreateCompact());
            IEnumerable<UiMenuButton> Rows() => Enumerable.Range(1, 14).Select(i => Button(i, 34, (short)(21 + 16 * (i - 1)), 256, i == 1 ? 14 : i - 1, i == 14 ? 1 : i + 1));
            var menus = new StockUiMenuController
            {
                Library = UiResourceLibrary.FromDefinitions(new[]
                {
                    Menu(StockUiConfigPages.Misc2Page, 366, 312, new[] { Button(8, 78, 222, 96, 10, 9), Button(9, 190, 222, 80, 8, 10), Button(10, 286, 222, 64, 9, 8) }),
                    Menu(StockUiMenuController.KeyAssignMovementMenu, 366, 248, Rows()),
                    Menu(StockUiMenuController.KeyAssignCommandsMenu, 366, 248, Rows()),
                    new UiMenuDefinition
                    {
                        Name = StockUiMenuEntries.MessageYesNoMenu,
                        Frame = new UiMenuFrame { X = 130, Y = 208, Width = 112, Height = 42, Anchor = UiAnchor.TopLeft },
                        Buttons = new List<UiMenuButton> { Button(1, 16, 6, 88, 2, 2), Button(2, 16, 22, 88, 1, 1) },
                    },
                }),
                GamepadProfile = () => hub.Profile,
            };
            menus.GamepadProfileEdited = edit => hub.Edit(edit, menus);
            return (menus, hub);
        }

        private static void Keys(InputState input, InputProfile profile, StockUiMenuController menus, params GordianKey[] held)
        {
            foreach (var key in Enum.GetValues<GordianKey>()) if (input.IsKeyHeld(key) && !held.Contains(key)) input.SetKeyUp(key);
            foreach (var key in held) input.SetKeyDown(key);
            input.SuppressKeyboardActions = menus.IsCapturingKeyboard;
            input.Update(profile, Tick);
            menus.ProcessInput(input, Tick);
        }

        private static StockUiOpenMenu OpenMovement(StockUiMenuController menus)
        {
            Assert.True(menus.Open(StockUiConfigPages.Misc2Page));
            menus.Top!.SelectedButtonId = StockUiMenuController.KeyAssignMovementButton;
            menus.Activate();
            var list = menus.Top!;
            Assert.Equal(StockUiListKind.KeyAssign, list.ListKind);
            Assert.Equal(StockUiMenuController.KeyAssignMovementMenu, list.Name);
            return list;
        }

        [Fact]
        public void OpenAssignmentWindow_RefreshesWhenAnotherCharacterChangesSharedLayout()
        {
            var full = InputProfile.CreateDefault();
            full.KeyboardLayout!.Mode = KeyboardMode.Full;
            var hub = new InputProfileHub(full);
            using var a = new Gordian.Engine.Sessions.CharacterSession("MenuRefresh_" + Guid.NewGuid().ToString("N"), 1, "fixture",
                new Gordian.Core.Network.SessionNetworkManager("127.0.0.1", 54230), hub);
            using var b = new Gordian.Engine.Sessions.CharacterSession("MenuRefresh_" + Guid.NewGuid().ToString("N"), 2, "fixture",
                new Gordian.Core.Network.SessionNetworkManager("127.0.0.1", 54230), hub);
            a.ActionService.Menus.Library = Controller().Menus.Library;
            var list = OpenMovement(a.ActionService.Menus);
            Assert.Equal("Num 8", list.Rows[0].Value);
            b.ActionService.Menus.SetSetting(StockUiSettingKey.KeyboardSize, 2);
            Assert.Equal("W", list.Rows[0].Value);
        }

        [Fact]
        public void LayeredAssignmentUi_ShowsAndEditsSharedMode()
        {
            var (menus, hub) = Controller();
            hub.SetProfile(InputProfile.CreateDefault());
            hub.Profile.KeyboardLayout!.Mode = KeyboardMode.Compact2;
            var list = OpenMovement(menus);
            Assert.Equal("W", list.Rows[0].Value);
            var input = new InputState();
            Keys(input, KeyboardLayout.Resolve(hub.Profile, KeyboardMode.Compact2), menus, GordianKey.Enter);
            Keys(input, KeyboardLayout.Resolve(hub.Profile, KeyboardMode.Compact2), menus);
            Keys(input, KeyboardLayout.Resolve(hub.Profile, KeyboardMode.Compact2), menus, GordianKey.S);
            // Keypad 8 / 2 are fixed keys in the compact sizes (#1039): the rows don't show them and keep them bound.
            Assert.Equal(new[] { "NumPad8", "S" }, hub.Profile.KeyboardLayout.Overrides["MoveForward"]);
            Assert.Equal(new[] { "NumPad2", "W" }, hub.Profile.KeyboardLayout.Overrides["MoveBackward"]);
            Assert.Equal(KeyboardMode.Compact2, hub.Profile.KeyboardLayout.Mode);
            Assert.Equal("S", list.Rows[0].Value);
        }

        [Fact]
        public void Movement_ListsRetailFunctionsAndTheirKeys()
        {
            var (menus, _) = Controller();
            var list = OpenMovement(menus);

            Assert.Equal(KeyboardAssignments.Movement.Count, list.Rows.Count);
            Assert.Equal("Move Up", list.Rows[0].Text);
            Assert.Equal("W", list.Rows[0].Value);
            int camera = KeyboardAssignments.Movement.ToList().FindIndex(f => f.TextIndex == 93);
            Assert.Equal("I, Up", list.Rows[camera].Value);
            // A two-context row shows only the keys that drive both: the arrow moves the menu cursor and the camera.
            int both = KeyboardAssignments.Movement.ToList().FindIndex(f => f.TextIndex == 101);
            Assert.Equal("Up", list.Rows[both].Value);
            Assert.True(list.CanScroll);
        }

        [Fact]
        public void Commands_OpensTheSecondWindow()
        {
            var (menus, _) = Controller();
            Assert.True(menus.Open(StockUiConfigPages.Misc2Page));
            menus.Top!.SelectedButtonId = StockUiMenuController.KeyAssignCommandsButton;
            menus.Activate();
            Assert.Equal(StockUiMenuController.KeyAssignCommandsMenu, menus.Top!.Name);
            // Retail's 29 rows in its order (retail client on local LSB, 2026-12-20, #1484), then GordianXI's own.
            Assert.Equal(new[] { "Attack", "Items", "Magic", "Abilities", "Weapon Skills", "Pet Commands", "Confirm", "Cancel", "Open Main Menu",
                "Select Window", "Hide/Show Window", "Take Screenshot", "Toggle Walk/Run", "Zoom In", "Zoom Out", "Ranged Attack", "Call For Help",
                "Equipment", "Change View", "Heal", "Check", "Chat: /Say", "Chat: /Party", "Chat: /Tell", "Chat: /Linkshell", "Chat: /Reply to tell",
                "Chat: /Unity", "Chat: /Linkshell2", "Chat: /AssistE or /AssistJ", "Reset Camera" }, menus.Top.Rows.Take(30).Select(r => r.Text));
        }

        /// <summary>Retail's default keys of the 29 rows, the same at every Keyboard Size (local LSB, 2026-12-20, #1484).</summary>
        [Theory]
        [InlineData(KeyboardMode.Full)]
        [InlineData(KeyboardMode.Compact1)]
        [InlineData(KeyboardMode.Compact2)]
        public void Commands_ShowRetailsDefaultKeys(KeyboardMode mode)
        {
            var profile = KeyboardLayout.Resolve(InputProfile.CreateDefault(), mode);
            Assert.Equal(new[] { "A", "I", "M", "J", "W", "B", "Y", "N", "-", "F", "]", "[", "Z", ".", ",", "-", "-", "E", "V", "H", "C",
                "S", "P", "T", "L", "R", "U", "X", "Q" }, KeyboardAssignments.Commands.Take(29).Select(f => KeyboardAssignments.Describe(profile, f)));
            Assert.Empty(KeyboardAssignments.KeysOf(profile, Command("Ranged Attack"))); // its "-" is an empty row, not the minus key
        }

        private static KeyboardFunction Command(string label) => KeyboardAssignments.Commands.Single(f => f.Label == label);

        private static KeyboardFunction Move(string label) => KeyboardAssignments.Movement.Single(f => f.Label == label);

        [Fact]
        public void CommandsKey_WorksWithCtrlAndAlt_SurvivesAReload_AndDefaultPutsItBack()
        {
            var shared = InputProfile.CreateDefault();
            KeyboardAssignments.Assign(shared, Command("Attack"), new InputChord(GordianKey.G));
            var saved = InputProfile.FromJson(shared.SaveToJson());
            var profile = KeyboardLayout.Resolve(saved, KeyboardMode.Compact2);
            foreach (var modifier in new[] { InputModifiers.Control, InputModifiers.Alt })
            {
                Assert.True(profile.TryGetAction(new InputChord(GordianKey.G, modifier), out var action));
                Assert.Equal(InputAction.ToggleAttack, action);
                Assert.False(profile.TryGetAction(new InputChord(GordianKey.A, modifier), out _));
            }
            Assert.False(profile.TryGetAction(new InputChord(GordianKey.G), out _));

            KeyboardAssignments.ResetDefaults(saved);
            Assert.Equal("A", KeyboardAssignments.Describe(KeyboardLayout.Resolve(saved, KeyboardMode.Compact2), Command("Attack")));
        }

        [Fact]
        public void CommandsKeyTakenFromAnotherRow_SwapsBothChords()
        {
            var profile = KeyboardLayout.Resolve(InputProfile.CreateDefault(), KeyboardMode.Compact2);
            profile.KeyboardLayout = null;
            KeyboardAssignments.Assign(profile, Command("Attack"), new InputChord(GordianKey.I));
            Assert.Equal("I", KeyboardAssignments.Describe(profile, Command("Attack")));
            Assert.Equal("A", KeyboardAssignments.Describe(profile, Command("Items")));
            // A row with no key has none to give: the other row goes blank, as on retail.
            KeyboardAssignments.Assign(profile, Command("Ranged Attack"), new InputChord(GordianKey.M));
            Assert.Equal("-", KeyboardAssignments.Describe(profile, Command("Magic")));
            // Plain keys are the Movement window's, so Items' old A took nothing from Move Left.
            Assert.Equal("A, Num 4", KeyboardAssignments.Describe(profile, Move("Move Left")));
        }

        /// <summary>Retail (local LSB, 2026-12-20): Heal on K in Commands left Movement's Heal on H, and Ctrl+K and Alt+K healed.</summary>
        [Fact]
        public void AFunctionInBothWindows_HasItsOwnKeyInEach()
        {
            var profile = KeyboardLayout.Resolve(InputProfile.CreateDefault(), KeyboardMode.Compact2);
            profile.KeyboardLayout = null;
            KeyboardAssignments.Assign(profile, Command("Heal"), new InputChord(GordianKey.K, InputModifiers.Control)); // the Ctrl pressed with it is dropped
            Assert.Equal("K", KeyboardAssignments.Describe(profile, Command("Heal")));
            Assert.Equal("H", KeyboardAssignments.Describe(profile, Move("Heal")));
            KeyboardAssignments.Assign(profile, Move("Heal"), new InputChord(GordianKey.G, InputModifiers.Alt));
            Assert.Equal("G", KeyboardAssignments.Describe(profile, Move("Heal")));
            Assert.Equal("K", KeyboardAssignments.Describe(profile, Command("Heal")));
        }

        /// <summary>Retail ignores a digit pressed for Attack and goes on waiting (local LSB, 2026-12-20): Ctrl+1 is a macro.</summary>
        [Fact]
        public void CommandsRow_IgnoresTheMacroPalettesKeys()
        {
            var (menus, hub) = Controller();
            var input = new InputState();
            Assert.True(menus.Open(StockUiConfigPages.Misc2Page));
            menus.Top!.SelectedButtonId = StockUiMenuController.KeyAssignCommandsButton;
            menus.Activate();
            Keys(input, hub.Profile, menus, GordianKey.Enter);
            Keys(input, hub.Profile, menus);
            Keys(input, hub.Profile, menus, GordianKey.D1);
            Assert.Equal(StockUiMenuController.KeyCapturePrompt, menus.Top!.Rows[0].Value);
            Keys(input, hub.Profile, menus);
            Keys(input, hub.Profile, menus, GordianKey.G);
            Assert.Equal("G", menus.Top.Rows[0].Value);
            Assert.Contains(new InputChord(GordianKey.D1, InputModifiers.Control), hub.Profile.GetChords(InputAction.MacroCtrl1));
        }

        [Fact]
        public void TheWindowsShareTheirCommonFunctions_InRetailsOrder()
        {
            var shared = KeyboardAssignments.Movement.Select(f => f.Label).Intersect(KeyboardAssignments.Commands.Select(f => f.Label)).ToHashSet();
            Assert.Equal(new HashSet<string> { "Confirm", "Cancel", "Open Main Menu", "Select Window", "Toggle Walk/Run", "Zoom In", "Zoom Out", "Change View",
                "Heal", "Hide/Show Window", "Take Screenshot" }, shared);
            Assert.All(KeyboardAssignments.Movement.Where(f => shared.Contains(f.Label)), f => Assert.Equal(KeyboardKeyUse.Plain, f.Use));
            Assert.Equal(new[] { "Move Up", "Move Down", "Move Left", "Move Right", "Menu Cursor & Camera Up", "Menu Cursor & Camera Down",
                "Move Camera Up", "Move Camera Down", "Move Camera Left", "Move Camera Right", "Zoom In", "Zoom Out" },
                KeyboardAssignments.Movement.Take(12).Select(f => f.Label));
            Assert.Equal(new[] { "Hide/Show Window", "Take Screenshot", "Turn Right", "Turn Left" }, KeyboardAssignments.Movement.TakeLast(4).Select(f => f.Label));
        }

        /// <summary>Against the retail table: every retail row's index holds its label.</summary>
        [Fact]
        public void RetailConfigRowTable_HoldsEveryRowsText()
        {
            Gordian.Tests.Shared.RetailData.SkipIfMissing();
            var rm = new Gordian.Core.Resources.ResourceManager(Gordian.Tests.Shared.RetailData.GameDirectory!);
            rm.InitializeFileTable();
            foreach (var function in KeyboardAssignments.All.Where(f => f.TextIndex >= 0))
            {
                Assert.True(rm.TryGetString(Gordian.Core.Resources.Models.DMsgCategory.MenuConfigRows, function.TextIndex, out var text));
                Assert.Equal(function.Label, text.Trim());
            }
        }

        [Fact]
        public void RowTakesTheNextKey_SwapsWithItsOwner_AndTheKeyDoesNotAlsoAct()
        {
            var (menus, hub) = Controller();
            var input = new InputState();
            var list = OpenMovement(menus);                   // Move Up: W
            Keys(input, hub.Profile, menus, GordianKey.Enter); // Confirm: wait for a key
            Keys(input, hub.Profile, menus);
            Assert.True(menus.IsCapturingKeyboard);
            Assert.Equal(StockUiMenuController.KeyCapturePrompt, list.Rows[0].Value);

            Keys(input, hub.Profile, menus, GordianKey.S);     // S belonged to Move Down
            Assert.False(input.IsActionHeld(InputAction.MoveBackward));
            Assert.Equal(new[] { new InputChord(GordianKey.S) }, hub.Profile.GetChords(InputAction.MoveForward));
            Assert.Contains(new InputChord(GordianKey.W), hub.Profile.GetChords(InputAction.MoveBackward));
            Assert.DoesNotContain(new InputChord(GordianKey.S), hub.Profile.GetChords(InputAction.MoveBackward));
            Assert.Equal("S", list.Rows[0].Value);
            Assert.Equal("W", list.Rows[1].Value);
            // The keyboard stays quiet until S is let go.
            Assert.True(menus.IsCapturingKeyboard);
            Keys(input, hub.Profile, menus);
            Assert.False(menus.IsCapturingKeyboard);
        }

        [Fact]
        public void ModifiersAreKept_EscapeGivesUp()
        {
            var (menus, hub) = Controller();
            var input = new InputState();
            var list = OpenMovement(menus);
            Keys(input, hub.Profile, menus, GordianKey.Enter);
            Keys(input, hub.Profile, menus);
            Keys(input, hub.Profile, menus, GordianKey.Escape);
            Assert.Equal("W", list.Rows[0].Value);
            Assert.Same(list, menus.Top); // Escape did not also close the window
            Keys(input, hub.Profile, menus);

            Keys(input, hub.Profile, menus, GordianKey.Enter);
            Keys(input, hub.Profile, menus);
            input.SetKeyDown(GordianKey.LeftCtrl);
            Keys(input, hub.Profile, menus, GordianKey.LeftCtrl, GordianKey.U);
            Assert.Equal("Ctrl+U", list.Rows[0].Value);
        }

        [Fact]
        public void ResetDefaults_PutsTheKeysBackAndKeepsThePad()
        {
            var profile = InputProfile.CreateDefault();
            KeyboardAssignments.Assign(profile, KeyboardAssignments.Movement[0], new InputChord(GordianKey.U));
            var padBefore = profile.GetChords(InputAction.Confirm).Where(c => c.IsGamepadChord).ToList();

            KeyboardAssignments.ResetDefaults(profile);
            profile = KeyboardLayout.Resolve(profile, KeyboardMode.Full);

            Assert.Equal(new[] { new InputChord(GordianKey.NumPad8) }, profile.GetChords(InputAction.MoveForward).Where(c => !c.IsGamepadChord));
            Assert.Equal(padBefore, profile.GetChords(InputAction.Confirm).Where(c => c.IsGamepadChord).ToList());
        }

        [Fact]
        public async System.Threading.Tasks.Task Default_AsksThenResets()
        {
            var (menus, hub) = Controller();
            hub.SetProfile(InputProfile.CreateDefault());
            var input = new InputState();
            hub.Edit(p => KeyboardAssignments.Assign(p, KeyboardAssignments.Movement[0], new InputChord(GordianKey.U)));
            Assert.True(menus.Open(StockUiConfigPages.Misc2Page));
            menus.Top!.SelectedButtonId = StockUiMenuController.KeyAssignDefaultButton;
            menus.Activate();
            Assert.Equal(StockUiMenuEntries.MessageYesNoMenu, menus.Top!.Name); // the prompt opens before Activate returns
            menus.Top.SelectedButtonId = 1; // Yes
            menus.Activate();
            // The answer arrives on a pool thread, which can be slow under load (#1182); the next input tick applies it.
            for (int i = 0; i < 500 && hub.Profile.KeyboardLayout!.Overrides.ContainsKey("MoveForward"); i++)
            {
                await System.Threading.Tasks.Task.Delay(10, TestContext.Current.CancellationToken);
                Keys(input, hub.Profile, menus);
            }
            Assert.Contains(new InputChord(GordianKey.NumPad8), KeyboardLayout.Resolve(hub.Profile, KeyboardMode.Full).GetChords(InputAction.MoveForward));
        }
    }
}
