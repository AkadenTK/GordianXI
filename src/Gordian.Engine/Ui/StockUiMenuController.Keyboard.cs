// src/Gordian.Engine/Ui/StockUiMenuController.Keyboard.cs
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Gordian.Core.Diagnostics;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Input;

namespace Gordian.Engine.Ui
{
    /// <summary>
    /// The keyboard's key-assignment windows (#337): Config -> Misc. 2 -> Key Assignment's Movement opens <c>k1assign</c>,
    /// Commands <c>k2assign</c> (their titles baked into the art), Default asks and puts every key back. Each row is a
    /// <see cref="KeyboardAssignments"/> function behind its key, "[ W ] Move Up". As on retail (local LSB, 2026-12-22, #1543) a
    /// letter, digit or punctuation key goes straight to the row under the pointer, swapping with the function that had it.
    /// GordianXI's own way in for the other keys (F5, Ctrl+U): Confirm on a row waits, for as long as it takes, for the next key
    /// (with its Ctrl / Alt / Shift; a retail Commands row takes it with Ctrl and with Alt); Escape gives up. The
    /// keyboard drives nothing while a row waits and until the assigned key is let go. Changes go to the user's shared input
    /// profile, so every multi-boxed character gets them (#314), and are saved to <c>input_profile.json</c>.
    /// </summary>
    public sealed partial class StockUiMenuController
    {
        /// <summary>The Movement window (movement, camera and cursor keys) and the Commands window (shortcut commands).</summary>
        public const string KeyAssignMovementMenu = "k1assign", KeyAssignCommandsMenu = "k2assign";

        /// <summary>Misc. 2's Key Assignment buttons: Movement, Commands, Default (help 151, 152, 153).</summary>
        public const int KeyAssignMovementButton = 8, KeyAssignCommandsButton = 9, KeyAssignDefaultButton = 10;

        /// <summary>Misc. 2's Compact 1 button, over which retail shows its key diagram, and the diagram's menu.</summary>
        public const int KeyDiagramButton = 6;
        public const string KeyDiagramMenu = "keylayou";

        /// <summary>The windows' rows (fourteen invisible 256 x 16 buttons from 34,21).</summary>
        public const int KeyAssignRows = 14;

        /// <summary>Shown in place of a row's name while the window waits for its key.</summary>
        public const string KeyCapturePrompt = "Press a key";

        /// <summary>The question Default asks: config row 143, wrapped onto two lines as retail draws it (local LSB, 2026-12-20, #1484).</summary>
        public const string KeyResetPrompt = "Reset keyboard assignment to default?";

        /// <summary>
        /// Whether the chat line is open. It owns the keyboard, so a clicked row does not start waiting for a key the line
        /// would take (#1612).
        /// </summary>
        public Func<bool>? ChatLineOpen { get; set; }

        private StockUiOpenMenu? _keyCaptureList;
        private int _keyCaptureEntry = -1;
        private bool _keyCaptureRelease;
        private int _pendingKeyReset;
        private string? _keyResetSnapshot;
        private KeyboardMode _keyResetMode;
        private KeyboardMode SharedKeyboardMode => (KeyboardMode)GetSetting(StockUiSettingKey.KeyboardSize);

        /// <summary>
        /// True while a keyboard window waits for a key, and after one was assigned until every key is let go: the keyboard
        /// then drives no action (<see cref="InputState.SuppressKeyboardActions"/>).
        /// </summary>
        public bool IsCapturingKeyboard => _keyCaptureList != null || _keyCaptureRelease;

        /// <summary>True while a keyboard window is on top: a character key pressed there is the pointed row's new key, not an action.</summary>
        public bool TakesCharacterKeys => Top is { ListKind: StockUiListKind.KeyAssign };

        /// <summary>The functions a keyboard window lists.</summary>
        private IReadOnlyList<KeyboardFunction> KeyFunctionsOf(StockUiOpenMenu menu) =>
            menu.Name.Equals(KeyAssignCommandsMenu, StringComparison.OrdinalIgnoreCase) ? KeyboardAssignments.Commands : KeyboardAssignments.MovementOf(SharedKeyboardMode);

        /// <summary>Misc. 2's Movement, Commands and Default buttons; false for any other button.</summary>
        private bool TryActivateKeyAssignment(StockUiOpenMenu top, UiMenuButton button)
        {
            if (top.ConfigPage?.Menu != StockUiConfigPages.Misc2Page) return false;
            switch (button.ButtonId)
            {
                case KeyAssignMovementButton or KeyAssignCommandsButton:
                    bool opened;
                    lock (_sync) opened = OpenKeyAssignList(button.ButtonId == KeyAssignMovementButton ? KeyAssignMovementMenu : KeyAssignCommandsMenu, top) != null;
                    if (opened) Changed?.Invoke();
                    return true;
                case KeyAssignDefaultButton:
                    _ = ConfirmKeyResetAsync();
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Opens a keyboard window over Misc. 2 (under the lock); null when its frame is missing.</summary>
        private StockUiOpenMenu? OpenKeyAssignList(string menuName, StockUiOpenMenu parent)
        {
            var library = _library;
            if (library == null || !library.TryGetMenu(menuName, out var definition))
            {
                GordianLog.Warn(LogCategories.Ui, $"Stock menu '{menuName}' is not available.");
                return null;
            }
            var menu = new StockUiOpenMenu(definition, parent, Array.Empty<string>(), null, listKind: StockUiListKind.KeyAssign);
            Refresh(menu);
            menu.SelectedButtonId = 1;
            var open = new StockUiOpenMenu[_open.Length + 1];
            Array.Copy(_open, open, _open.Length);
            open[^1] = menu;
            _open = open;
            return menu;
        }

        /// <summary>
        /// The rows: each function's label (retail wording from the config row table), its key (<see cref="StockUiListRow.Value"/>)
        /// and any others it has (<see cref="StockUiListRow.Note"/>; retail's rows have one).
        /// </summary>
        private void RefreshKeyAssign(StockUiOpenMenu menu)
        {
            var profile = GamepadProfile?.Invoke();
            if (profile != null) profile = KeyboardLayout.Resolve(profile, SharedKeyboardMode);
            var functions = KeyFunctionsOf(menu);
            var rows = new List<StockUiListRow>(functions.Count);
            for (int i = 0; i < functions.Count; i++)
            {
                var function = functions[i];
                string label = function.TextIndex >= 0 ? StockUiFontColors.Text(ConfigRowText, function.TextIndex, function.Label) : function.Label;
                if (ReferenceEquals(_keyCaptureList, menu) && _keyCaptureEntry == i) label = KeyCapturePrompt;
                var keys = profile != null ? KeyboardAssignments.KeyNamesOf(profile, function) : Array.Empty<string>();
                rows.Add(new StockUiListRow(rows.Count + 1, label, false, Value: keys.Count > 0 ? keys[0] : string.Empty,
                    Note: keys.Count > 1 ? string.Join(", ", System.Linq.Enumerable.Skip(keys, 1)) : null));
            }
            menu.Rows = rows;
        }

        /// <summary>
        /// Confirm on a row: wait for its key. Nothing while the chat line is open, when only a click gets here (#1612); it
        /// buzzes (<see cref="RefusesConfirm"/>).
        /// </summary>
        private void ActivateKeyAssign(StockUiOpenMenu list, int buttonId)
        {
            if (ChatLineOpen?.Invoke() == true) return;
            int index = list.EntryIndex(buttonId);
            if (index < 0 || index >= KeyFunctionsOf(list).Count) return;
            if (GamepadProfile?.Invoke() == null || GamepadProfileEdited == null)
            {
                NoticePosted?.Invoke("Keyboard: key assignment is not available in this session.");
                return;
            }
            lock (_sync)
            {
                _keyCaptureList = list;
                _keyCaptureEntry = index;
                Refresh(list);
            }
            Changed?.Invoke();
        }

        /// <summary>
        /// Asks, then leaves the reset for the next input tick: the answer arrives on a pool thread, and the shared profile
        /// is only edited from the input loop's thread.
        /// </summary>
        private async Task ConfirmKeyResetAsync()
        {
            var profile = GamepadProfile?.Invoke();
            if (profile is not { Version: 1, KeyboardLayout.Supported: true })
            {
                NoticePosted?.Invoke("Unsupported keyboard catalog; a compatible build is required.");
                return;
            }
            _keyResetSnapshot = profile.SaveToJson();
            _keyResetMode = SharedKeyboardMode;
            GordianLog.Info(LogCategories.Input, $"Keyboard: Default asked at {_keyResetMode}; Yes clears known SHARED keyboard overrides for all characters. Controller, camera, mouse and unknown entries stay unchanged.");
            bool yes = await PromptYesNoAsync(KeyResetPrompt, defaultYes: false).ConfigureAwait(false);
            if (yes) Volatile.Write(ref _pendingKeyReset, 1);
        }

        /// <summary>
        /// Runs before the menus take the tick's input. While a window waits, the first assignable key pressed (with the
        /// modifiers held) is assigned; Escape, the gamepad's Cancel or closing the window give up. Returns true while it owns the
        /// input (until the assigned key is let go).
        /// </summary>
        private bool ProcessKeyboardCapture(InputState input)
        {
            if (Interlocked.Exchange(ref _pendingKeyReset, 0) == 1 && GamepadProfileEdited is { } reset)
            {
                if (_keyResetSnapshot != GamepadProfile?.Invoke()?.SaveToJson() || _keyResetMode != SharedKeyboardMode)
                {
                    NoticePosted?.Invoke("Keyboard or layout changed. Review reset again.");
                    return false;
                }
                reset(KeyboardAssignments.ResetDefaults);
                GordianLog.Info(LogCategories.Input, "Keyboard: every key back on its default function.");
                Changed?.Invoke();
            }

            if (_keyCaptureRelease && _keyCaptureList == null && !input.AnyKeyHeld) _keyCaptureRelease = false;

            var list = _keyCaptureList;
            if (list == null) return _keyCaptureRelease || TakeCharacterKey(input);
            if (!ReferenceEquals(Top, list))
            {
                EndKeyCapture(list, release: false);
                return false;
            }

            if (input.WasActionTriggeredByGamepad(InputAction.Cancel))
            {
                SoundCue?.Invoke(StockUiSoundCue.MenuCancel);
                EndKeyCapture(list, release: true);
                return true;
            }
            foreach (var key in input.KeysPressed)
            {
                if (key == GordianKey.Escape)
                {
                    SoundCue?.Invoke(StockUiSoundCue.MenuCancel);
                    EndKeyCapture(list, release: true);
                    return true;
                }
                if (AssignKey(list, _keyCaptureEntry, new InputChord(key, input.CurrentModifiers & ~InputModifiers.Super))) return true;
            }
            return true;
        }

        /// <summary>A character key pressed alone over a keyboard window: the pointed row's new key.</summary>
        private bool TakeCharacterKey(InputState input)
        {
            if (input.CurrentModifiers != InputModifiers.None || !TakesCharacterKeys || Top is not { } list || GamepadProfile?.Invoke() == null || GamepadProfileEdited == null) return false;
            foreach (var key in input.KeysPressed)
            {
                if (KeyboardAssignments.IsCharacterKey(key) && AssignKey(list, list.EntryIndex(list.SelectedButtonId), new InputChord(key))) return true;
            }
            return false;
        }

        /// <summary>Assigns a pressed key to a window's row; false when the row cannot take it.</summary>
        private bool AssignKey(StockUiOpenMenu list, int entry, InputChord chord)
        {
            var functions = KeyFunctionsOf(list);
            if (entry < 0 || entry >= functions.Count) return false;
            var function = functions[entry];
            if (GamepadProfile?.Invoke() is not { } current) return false;
            var shown = KeyboardLayout.Resolve(current, SharedKeyboardMode);
            if (shown.KeyboardLayout is { } layout) layout.Mode = SharedKeyboardMode;
            if (!KeyboardAssignments.IsAssignable(shown, function, chord)) return false;
            GamepadProfileEdited?.Invoke(profile =>
            {
                if (profile.Version != 1) return;
                if (profile.KeyboardLayout == null) KeyboardAssignments.Assign(profile, function, chord);
                else if (profile.KeyboardLayout.Supported)
                {
                    var effective = KeyboardLayout.Resolve(profile, SharedKeyboardMode);
                    effective.KeyboardLayout!.Mode = SharedKeyboardMode;
                    KeyboardAssignments.Assign(effective, function, chord);
                    profile.KeyboardLayout.Overrides = effective.KeyboardLayout.Overrides;
                    profile.KeyboardLayout.CtrlAltOverrides = effective.KeyboardLayout.CtrlAltOverrides;
                }
                else NoticePosted?.Invoke("Unsupported keyboard catalog; assignment unchanged.");
            });
            GordianLog.Info(LogCategories.Input, $"Keyboard: {string.Join(", ", System.Linq.Enumerable.Select(function.ChordsFor(chord), KeyboardAssignments.KeyName))} assigned to {function.Label}.");
            SoundCue?.Invoke(StockUiSoundCue.Select);
            EndKeyCapture(list, release: true);
            return true;
        }

        private void EndKeyCapture(StockUiOpenMenu list, bool release)
        {
            lock (_sync)
            {
                _keyCaptureList = null;
                _keyCaptureEntry = -1;
                _keyCaptureRelease = release;
                Refresh(list);
            }
            Changed?.Invoke();
        }

        /// <summary>
        /// The Compact 1 key diagram's caps (<c>keylayou</c>'s buttons 1-20) and the functions whose keys they show. Read off
        /// retail's diagram, which follows a changed key (local LSB, 2026-12-22, #1543).
        /// </summary>
        private static readonly (int Cap, InputAction Action)[] KeyDiagramCaps =
        {
            (1, InputAction.MoveForward), (2, InputAction.TurnLeft), (3, InputAction.MoveBackward), (4, InputAction.TurnRight),
            (5, InputAction.ToggleWalkRun), (6, InputAction.ToggleAutorun), (7, InputAction.CycleLogWindow), (8, InputAction.ToggleCameraMode),
            (9, InputAction.Confirm), (10, InputAction.Heal), (11, InputAction.Cancel), (12, InputAction.OpenMenu),
            (13, InputAction.Screenshot), (14, InputAction.ToggleWindows), (15, InputAction.MenuUp), (16, InputAction.MenuLeft),
            (17, InputAction.MenuDown), (18, InputAction.MenuRight), (19, InputAction.CameraZoomOut), (20, InputAction.CameraZoomIn),
        };

        /// <summary>
        /// The one-character keys on the diagram's caps, by button id: Compact 1's whatever the Keyboard Size, as on retail.
        /// </summary>
        private IReadOnlyDictionary<int, string> KeyDiagram()
        {
            var caps = new Dictionary<int, string>();
            if (GamepadProfile?.Invoke() is not { } shared) return caps;
            var profile = KeyboardLayout.Resolve(shared, KeyboardMode.Compact1);
            if (profile.KeyboardLayout is { } layout) layout.Mode = KeyboardMode.Compact1;
            foreach (var (cap, action) in KeyDiagramCaps)
            {
                foreach (var function in KeyboardAssignments.Movement)
                {
                    if (function.Actions[0] != action) continue;
                    foreach (string name in KeyboardAssignments.KeyNamesOf(profile, function))
                        if (name.Length == 1) caps.TryAdd(cap, name);
                }
            }
            return caps;
        }
    }
}
