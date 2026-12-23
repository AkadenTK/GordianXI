// src/Gordian.Engine/Input/KeyboardAssignments.cs
using System;
using System.Collections.Generic;
using System.Linq;

namespace Gordian.Engine.Input
{
    /// <summary>Which of an action's key chords a key-assignment row shows and changes (#1484).</summary>
    public enum KeyboardKeyUse
    {
        /// <summary>Every keyboard chord, as pressed with its Ctrl / Alt / Shift.</summary>
        Any,

        /// <summary>The key without Ctrl or Alt: a Movement row whose function the Commands window lists too.</summary>
        Plain,

        /// <summary>The key with Ctrl and with Alt, two chords: retail's Commands rows, which show the key alone ("A").</summary>
        CtrlAlt,
    }

    /// <summary>
    /// One assignable keyboard function of the key-assignment windows (#337): its label and the actions one key drives. As
    /// with <see cref="GamepadFunction"/>, a function can drive actions of both contexts ("Menu Cursor &amp; Camera Up" moves
    /// the menu cursor while a menu is open and the camera otherwise).
    /// </summary>
    /// <param name="Label">English label, used when the config row table is not read.</param>
    /// <param name="TextIndex">The config row table (ROM/165/74) row with retail's wording, or -1 for GordianXI functions.</param>
    /// <param name="Actions">The actions the assigned key drives.</param>
    public sealed record KeyboardFunction(string Label, int TextIndex, params InputAction[] Actions)
    {
        /// <summary>Which chords of the actions are this row's.</summary>
        public KeyboardKeyUse Use { get; init; }

        /// <summary>Whether a keyboard chord of the function's actions is this row's.</summary>
        public bool Owns(InputChord chord) =>
            Use == KeyboardKeyUse.Any || (Use == KeyboardKeyUse.CtrlAlt) == KeyboardLayout.IsCtrlAlt(chord);

        /// <summary>The chords the row gets when <paramref name="pressed"/> is the key pressed for it.</summary>
        public IReadOnlyList<InputChord> ChordsFor(InputChord pressed) => Use switch
        {
            KeyboardKeyUse.CtrlAlt => new[] { new InputChord(pressed.Key, InputModifiers.Control), new InputChord(pressed.Key, InputModifiers.Alt) },
            KeyboardKeyUse.Plain => new[] { new InputChord(pressed.Key, pressed.Modifiers & ~(InputModifiers.Control | InputModifiers.Alt)) },
            _ => new[] { pressed },
        };

        /// <summary>Whether the function is used while a stock menu is open (menu navigation).</summary>
        public bool HasMenuContext => Actions.Any(InputProfile.IsMenuNavigationAction);

        /// <summary>Whether the function is used outside menus.</summary>
        public bool HasGameContext => Actions.Any(a => !InputProfile.IsMenuNavigationAction(a));

        /// <summary>Two functions compete for a key when they are used in the same context.</summary>
        public bool SharesContextWith(KeyboardFunction other) =>
            (HasMenuContext && other.HasMenuContext) || (HasGameContext && other.HasGameContext);
    }

    /// <summary>
    /// The keyboard's key assignment (#337), behind retail's two windows opened from Config &gt; Misc. 2's Key Assignment row:
    /// <c>k1assign</c>, "Movement" (help 151 / 277: movement, cursor and camera keys) and <c>k2assign</c>, "Commands" (help
    /// 152 / 278: shortcut commands); the row's Default (help 153) puts the keys back. Both windows are titled "Keyboard"
    /// (title 69, ROM/165/76).
    /// <para>
    /// The function names are retail's, from the config row table (ROM/165/74 rows 89-142: 89-111 the Movement window's,
    /// 112-142 the Commands window's; read 2026-11-02). The rows and their order are retail's (retail client on local LSB,
    /// 2026-11-07, Key_Assignment_Movement_*.png and Key_Assignment_Commands_*.png): Movement lists 30 rows (Move Up, Down,
    /// Left, Right, Menu Cursor &amp; Camera Up, Down, Left, Right, Move Camera Up, Down, Left, Right, Zoom In, Zoom Out,
    /// Menu/Target Cursor Up, Down, Left, Right, Confirm, Cancel, Change View, Autorun, Heal, Select Window, Open Main Menu,
    /// Toggle Walk/Run, Hide/Show Window, Take Screenshot, Turn Right, Turn Left; the last two at Compact 2 only, #1543) and Commands 29 (Attack, Items, Magic,
    /// Abilities, Weapon Skills, Pet Commands, Confirm, Cancel, Open Main Menu, Select Window, Hide/Show Window, Take
    /// Screenshot, Toggle Walk/Run, Zoom In, Zoom Out, Ranged Attack, Call For Help, Equipment, Change View, Heal, Check,
    /// then the Chat: rows /Say, /Party, /Tell, /Linkshell, /Reply to tell, /Unity, /Linkshell2, /AssistE or /AssistJ).
    /// The two windows are separate key maps (retail client on local LSB, 2026-12-20, #1484): a Commands key works with Ctrl
    /// or Alt held, a Movement key on its own. A function in both windows is a row in each with its own key: with Heal moved
    /// to K in Commands, Ctrl+K and Alt+K healed and Movement still listed H. Retail's Move Left / Right (A / D) move as the left stick pushed sideways does and its Turn Left / Right
    /// (Q / E) pan the camera as the right stick does (the maintainer on retail, round 5 of the 2026-11-03 test);
    /// GordianXI's compact defaults and these rows do the same. GordianXI's own keyboard functions (camera reset, lock-on,
    /// target cycling, the chat line) follow the Commands window's retail rows, with GordianXI wording.
    /// </para>
    /// <para>
    /// Assigning works as the gamepad list's does (<see cref="GamepadAssignments.Assign"/>): a function gets one key, and
    /// another function of the same context that had the key gets the function's previous key (a swap, the maintainer's
    /// choice, round 3). <b>Differs from retail</b>, which leaves the other row blank: Attack on I empties Items (#1484).
    /// Gamepad and mouse bindings are never touched.
    /// </para>
    /// </summary>
    public static class KeyboardAssignments
    {
        /// <summary>A Movement row whose function Commands lists too.</summary>
        private static KeyboardFunction Plain(string label, int textIndex, InputAction action) => new(label, textIndex, action) { Use = KeyboardKeyUse.Plain };

        /// <summary>A retail row of the Commands window.</summary>
        private static KeyboardFunction Shortcut(string label, int textIndex, InputAction action) => new(label, textIndex, action) { Use = KeyboardKeyUse.CtrlAlt };

        /// <summary>The Movement window's functions (<c>k1assign</c>), in retail's list order.</summary>
        public static IReadOnlyList<KeyboardFunction> Movement { get; } = new[]
        {
            new KeyboardFunction("Move Up", 89, InputAction.MoveForward),
            new KeyboardFunction("Move Down", 90, InputAction.MoveBackward),
            new KeyboardFunction("Move Left", 92, InputAction.TurnLeft),
            new KeyboardFunction("Move Right", 91, InputAction.TurnRight),
            new KeyboardFunction("Menu Cursor & Camera Up", 101, InputAction.MenuUp, InputAction.CameraPitchUp),
            new KeyboardFunction("Menu Cursor & Camera Down", 102, InputAction.MenuDown, InputAction.CameraPitchDown),
            new KeyboardFunction("Menu Cursor & Camera Left", 104, InputAction.MenuLeft, InputAction.CameraYawLeft),
            new KeyboardFunction("Menu Cursor & Camera Right", 103, InputAction.MenuRight, InputAction.CameraYawRight),
            new KeyboardFunction("Move Camera Up", 93, InputAction.CameraPitchUp),
            new KeyboardFunction("Move Camera Down", 94, InputAction.CameraPitchDown),
            new KeyboardFunction("Move Camera Left", 96, InputAction.CameraYawLeft),
            new KeyboardFunction("Move Camera Right", 95, InputAction.CameraYawRight),
            Plain("Zoom In", 137, InputAction.CameraZoomIn),
            Plain("Zoom Out", 136, InputAction.CameraZoomOut),
            // With no menu open retail's Up key targeted the first of the party, yourself (local LSB, 2026-12-22, #1543).
            new KeyboardFunction("Menu/Target Cursor Up", 97, InputAction.MenuUp, InputAction.TargetPartyUp),
            new KeyboardFunction("Menu/Target Cursor Down", 98, InputAction.MenuDown, InputAction.TargetPartyDown),
            new KeyboardFunction("Menu/Target Cursor Left", 100, InputAction.MenuLeft, InputAction.TargetCursorLeft),
            new KeyboardFunction("Menu/Target Cursor Right", 99, InputAction.MenuRight, InputAction.TargetCursorRight),
            Plain("Confirm", 105, InputAction.Confirm),
            Plain("Cancel", 106, InputAction.Cancel),
            Plain("Change View", 107, InputAction.ToggleCameraMode),
            new KeyboardFunction("Autorun", 108, InputAction.ToggleAutorun),
            Plain("Heal", 109, InputAction.Heal),
            Plain("Select Window", 110, InputAction.CycleLogWindow),
            Plain("Open Main Menu", 111, InputAction.OpenMenu),
            Plain("Toggle Walk/Run", 138, InputAction.ToggleWalkRun),
            Plain("Hide/Show Window", 142, InputAction.ToggleWindows),
            Plain("Take Screenshot", 141, InputAction.Screenshot),
            // Retail's last two rows (the config row table has no text for them): they pan the camera as the right stick does.
            new KeyboardFunction("Turn Right", -1, InputAction.CameraPanRight),
            new KeyboardFunction("Turn Left", -1, InputAction.CameraPanLeft),
        };

        /// <summary>
        /// The Movement rows at a Keyboard Size: Turn Right / Left, the last two, only at Compact 2 (retail client on local LSB,
        /// 2026-12-22: 30 rows there, 28 at Full and Compact 1; #1543).
        /// </summary>
        public static IReadOnlyList<KeyboardFunction> MovementOf(KeyboardMode mode) => mode == KeyboardMode.Compact2 ? Movement : MovementWithoutTurn;

        private static readonly IReadOnlyList<KeyboardFunction> MovementWithoutTurn =
            Movement.Where(f => !f.Actions.Contains(InputAction.CameraPanRight) && !f.Actions.Contains(InputAction.CameraPanLeft)).ToArray();

        /// <summary>The Commands window's functions (<c>k2assign</c>): retail's 29 in its list order, then GordianXI's own.</summary>
        public static IReadOnlyList<KeyboardFunction> Commands { get; } = new[]
        {
            Shortcut("Attack", 112, InputAction.ToggleAttack),
            Shortcut("Items", 113, InputAction.OpenItems),
            Shortcut("Magic", 114, InputAction.OpenMagic),
            Shortcut("Abilities", 115, InputAction.OpenJobAbilities),
            Shortcut("Weapon Skills", 116, InputAction.OpenWeaponSkills),
            Shortcut("Pet Commands", 133, InputAction.OpenPetCommands),
            Shortcut("Confirm", 134, InputAction.Confirm),
            Shortcut("Cancel", 135, InputAction.Cancel),
            Shortcut("Open Main Menu", 140, InputAction.OpenMenu),
            Shortcut("Select Window", 139, InputAction.CycleLogWindow),
            Shortcut("Hide/Show Window", 142, InputAction.ToggleWindows),
            Shortcut("Take Screenshot", 141, InputAction.Screenshot),
            Shortcut("Toggle Walk/Run", 138, InputAction.ToggleWalkRun),
            Shortcut("Zoom In", 137, InputAction.CameraZoomIn),
            Shortcut("Zoom Out", 136, InputAction.CameraZoomOut),
            Shortcut("Ranged Attack", 117, InputAction.RangedAttack),
            Shortcut("Call For Help", 118, InputAction.CallForHelp),
            Shortcut("Equipment", 119, InputAction.OpenEquipment),
            Shortcut("Change View", 120, InputAction.ToggleCameraMode),
            Shortcut("Heal", 121, InputAction.Heal),
            Shortcut("Check", 122, InputAction.CheckTarget),
            Shortcut("Chat: /Say", 123, InputAction.OpenSayChat),
            Shortcut("Chat: /Party", 124, InputAction.OpenPartyChat),
            Shortcut("Chat: /Tell", 125, InputAction.OpenTellChat),
            Shortcut("Chat: /Linkshell", 126, InputAction.OpenLinkshellChat),
            Shortcut("Chat: /Reply to tell", 130, InputAction.ReplyToTell),
            Shortcut("Chat: /Unity", 129, InputAction.OpenUnityChat),
            Shortcut("Chat: /Linkshell2", 127, InputAction.OpenLinkshell2Chat),
            Shortcut("Chat: /AssistE or /AssistJ", 128, InputAction.OpenAssistChat),
            // GordianXI's own keyboard functions.
            new KeyboardFunction("Reset Camera", -1, InputAction.ResetCamera),
            new KeyboardFunction("Lock On", -1, InputAction.ToggleLockOn),
            new KeyboardFunction("Cycle Target Right", -1, InputAction.TargetNearest),
            new KeyboardFunction("Cycle Target Left", -1, InputAction.TargetPrevious),
            new KeyboardFunction("Target Self", -1, InputAction.TargetSelf),
            new KeyboardFunction("Open Chat", -1, InputAction.OpenChat),
        };

        /// <summary>Both windows' functions: a key is taken from any of them when assigned.</summary>
        public static IEnumerable<KeyboardFunction> All => Movement.Concat(Commands);

        /// <summary>
        /// The keys a function has in <paramref name="profile"/>: the keyboard chords every one of its actions has (a
        /// two-context function shows only the keys that drive both, and a one-action row leaves those to it: I is Menu Cursor
        /// &amp; Camera Up's, not Move Camera Up's) and the row owns (<see cref="KeyboardFunction.Owns"/>), in the order the first
        /// action lists them. The compact sizes' fixed keys (<see cref="IsFixed"/>) are left out, as on retail, but M, which
        /// a row can be given, shows when it is the row's only key.
        /// </summary>
        public static IReadOnlyList<InputChord> KeysOf(InputProfile profile, KeyboardFunction function)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(function);
            var keys = new List<InputChord>();
            InputChord? alone = null;
            foreach (var chord in profile.GetChords(function.Actions[0]))
            {
                if (!IsKeyboard(chord) || !function.Owns(chord) || keys.Contains(chord)) continue;
                if (function.Actions.Length == 1 && Movement.Any(f => f.Actions.Length > 1 && f.Actions.Contains(function.Actions[0]) && DrivesAll(f, chord))) continue;
                if (!DrivesAll(function, chord)) continue;
                if (!IsFixed(profile, function.Actions[0], chord)) keys.Add(chord);
                else if (IsCharacterKey(chord.Key)) alone = chord;
            }
            if (keys.Count == 0 && alone is { } only) keys.Add(only);
            return keys;

            bool DrivesAll(KeyboardFunction f, InputChord chord) => f.Actions.All(a => profile.GetChords(a).Contains(chord));
        }

        /// <summary>
        /// The function's keys as the list shows them ("W, Up"), empty when it has none (as retail: "-" is a key). A Commands row shows a key bound with
        /// both Ctrl and Alt once, alone, as retail does ("A").
        /// </summary>
        public static string Describe(InputProfile profile, KeyboardFunction function) => string.Join(", ", KeyNamesOf(profile, function));

        /// <summary>The names <see cref="Describe"/> joins.</summary>
        public static IReadOnlyList<string> KeyNamesOf(InputProfile profile, KeyboardFunction function)
        {
            var keys = KeysOf(profile, function);
            return keys.Select(chord => function.Use == KeyboardKeyUse.CtrlAlt && function.ChordsFor(chord).All(keys.Contains)
                ? KeyName(new InputChord(chord.Key))
                : KeyName(chord)).Distinct().ToArray();
        }

        /// <summary>
        /// Assigns <paramref name="key"/> to <paramref name="function"/>: the function loses its other keys
        /// and gets this one (<see cref="KeyboardFunction.ChordsFor"/>: with Ctrl and with Alt in the Commands window). Any other
        /// function of the same context that had the key gets the function's previous key instead (a swap; nothing when it had
        /// none), and actions outside both windows let it go, so the key drives one function per context. A row that takes
        /// its key as pressed empties a Commands row it takes Ctrl or Alt with a key from: that row needs both.
        /// <para>With a keyboard layout, a change to an action's Ctrl / Alt keys alone is saved apart
        /// (<see cref="KeyboardLayout.CtrlAltOverrides"/>), so its plain key stays each Keyboard Size's own.</para>
        /// </summary>
        public static void Assign(InputProfile profile, KeyboardFunction function, InputChord key)
        {
            if (profile.KeyboardLayout is { } layout)
            {
                if (!layout.Supported) throw new InvalidOperationException("Unsupported keyboard catalog; use a compatible build.");
                var effective = KeyboardLayout.Resolve(profile, layout.Mode);
                var before = effective.Bindings.ToDictionary(p => p.Key, p => p.Value.Where(IsKeyboard).ToArray());
                AssignRaw(effective, function, key);
                foreach (var action in before.Keys.Union(effective.Bindings.Keys).Union(function.Actions))
                {
                    var after = effective.GetChords(action).Where(IsKeyboard).ToArray();
                    if (!function.Actions.Contains(action) && before.TryGetValue(action, out var old) && old.SequenceEqual(after)) continue;
                    string name = action.ToString();
                    var plainBefore = (before.TryGetValue(action, out var had) ? had : Array.Empty<InputChord>()).Where(c => !KeyboardLayout.IsCtrlAlt(c));
                    bool ctrlAltOnly = !layout.Overrides.ContainsKey(name)
                        && (function.Use == KeyboardKeyUse.CtrlAlt || !function.Actions.Contains(action))
                        && plainBefore.SequenceEqual(after.Where(c => !KeyboardLayout.IsCtrlAlt(c)));
                    var names = after.Where(c => !ctrlAltOnly || KeyboardLayout.IsCtrlAlt(c)).Select(c => c.ToString()).ToList();
                    foreach (var saved in new[] { layout.Overrides, layout.CtrlAltOverrides })
                    {
                        if (saved.Remove(name, out var kept)) names.AddRange(kept.Where(n => !InputChord.TryParse(n, out var c) || !IsKeyboard(c)));
                    }
                    (ctrlAltOnly ? layout.CtrlAltOverrides : layout.Overrides)[name] = names;
                }
                return;
            }
            AssignRaw(profile, function, key);
        }

        private static void AssignRaw(InputProfile profile, KeyboardFunction function, InputChord key)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(function);
            if (!IsKeyboard(key)) throw new ArgumentException("Assign one keyboard key.", nameof(key));

            var keys = function.ChordsFor(key);
            // A compact size's fixed key put back on its function (a change at Full took it) joins the row's key, which stays: the
            // row doesn't list the fixed one. M, a letter, replaces it.
            bool putBack = !IsCharacterKey(key.Key) && keys.All(k => function.Actions.All(a => IsFixed(profile, a, k)));
            var previous = putBack ? Array.Empty<InputChord>() : KeysOf(profile, function);
            var swapIn = previous.Where(c => c.Key == previous[0].Key && !keys.Contains(c)).ToList();
            // What the windows show before anything changes; the Turn rows show nothing at the sizes that leave them out.
            var movement = MovementOf(profile.KeyboardLayout?.Mode ?? KeyboardMode.Compact2);
            var shownBy = All.Where(f => movement.Contains(f) || Commands.Contains(f)).ToDictionary(f => f, f => KeysOf(profile, f));

            // The function's own keys go first: a row that shares an action with it (Move Camera Up with Menu Cursor & Camera
            // Up) keeps what the swap gives it.
            foreach (var action in function.Actions)
            {
                if (profile.Bindings.TryGetValue(action, out var chords)) chords.RemoveAll(c => previous.Contains(c) || (IsKeyboard(c) && !IsListed(action, c)));
            }

            foreach (var other in All)
            {
                if (ReferenceEquals(other, function) || !other.SharesContextWith(function)) continue;
                // A row that did not show the key (GordianXI's M beside Open Main Menu's -) loses it without a swap, unless a
                // row it shares the action with did (Move Camera Up beside Menu Cursor & Camera Up): that one gets the swap.
                foreach (var action in other.Actions)
                {
                    var lost = keys.Where(k => other.Owns(k) && profile.GetChords(action).Contains(k)
                        && (Shows(other, k) || !All.Any(f => f.Actions.Contains(action) && Shows(f, k)))).ToList();
                    if (lost.Count == 0) continue;
                    if (other.Use == KeyboardKeyUse.CtrlAlt && function.Use != KeyboardKeyUse.CtrlAlt)
                    {
                        // Half a Commands key is no key: let both chords go, and leave the row visibly blank.
                        foreach (var chord in other.ChordsFor(key)) profile.Unbind(action, chord);
                        continue;
                    }
                    foreach (var chord in lost) profile.Unbind(action, chord);
                    // A row that had the key with Ctrl alone gets the previous key with Ctrl alone.
                    foreach (var chord in swapIn.Where(c => other.Owns(c) && lost.Any(l => Shows(other, l))
                        && (function.Use != KeyboardKeyUse.CtrlAlt || lost.Any(l => l.Modifiers == c.Modifiers)))) profile.Bind(action, chord);
                }
            }

            // Chords neither window lists (macros, the party targets, a chat action's plain key) let the key go too.
            foreach (var action in profile.Bindings.Keys.ToList())
            {
                bool menu = InputProfile.IsMenuNavigationAction(action);
                if ((menu && function.HasMenuContext) || (!menu && function.HasGameContext))
                {
                    foreach (var chord in keys.Where(k => !IsListed(action, k))) profile.Unbind(action, chord);
                }
            }

            foreach (var action in function.Actions)
            {
                foreach (var chord in keys) profile.Bind(action, chord);
            }

            bool Shows(KeyboardFunction row, InputChord chord) => shownBy.TryGetValue(row, out var shown) && shown.Contains(chord);
        }

        /// <summary>
        /// Whether a row of either window shows the chord when the action has it. Builds before #1484 could put a chat action on
        /// a plain key, which no row shows now: assigning the action or the key again lets it go.
        /// </summary>
        private static bool IsListed(InputAction action, InputChord chord) => All.Any(f => f.Actions.Contains(action) && f.Owns(chord));

        /// <summary>
        /// Releases known layered keyboard overrides to the selected catalog. Unknown entries and all non-keyboard
        /// settings stay. Direct legacy factory callers without provenance use Full; files migrate on load.
        /// </summary>
        public static void ResetDefaults(InputProfile profile)
        {
            ArgumentNullException.ThrowIfNull(profile);
            if (profile.KeyboardLayout is { } layout)
            {
                if (!layout.Supported) throw new InvalidOperationException("Unsupported keyboard catalog; use a compatible build.");
                foreach (var saved in new[] { layout.Overrides, layout.CtrlAltOverrides })
                    foreach (var name in saved.Keys.ToArray())
                        if (Enum.TryParse<InputAction>(name, out var action) && Enum.IsDefined(action)
                            && saved[name].All(n => InputChord.TryParse(n, out var c) && IsKeyboard(c)))
                            saved.Remove(name);
                return;
            }
            // Compatibility for direct factory callers. Persisted profiles migrate before reaching the UI.
            var defaults = KeyboardLayout.Catalog(KeyboardMode.Full);
            foreach (var chords in profile.Bindings.Values) chords.RemoveAll(IsKeyboard);
            foreach (var (action, chords) in defaults.Bindings)
            {
                foreach (var chord in chords)
                {
                    if (IsKeyboard(chord)) profile.Bind(action, chord);
                }
            }
        }

        /// <summary>Whether a key can be assigned: not a modifier on its own, and not Escape (which gives up the wait).</summary>
        public static bool IsAssignable(GordianKey key) => key is not (GordianKey.None or GordianKey.Escape
            or GordianKey.LeftShift or GordianKey.RightShift or GordianKey.LeftCtrl or GordianKey.RightCtrl
            or GordianKey.LeftAlt or GordianKey.RightAlt or GordianKey.LeftSuper or GordianKey.RightSuper);

        /// <summary>
        /// Whether the function can take the key: a Commands row can't have the macro palette's keys (Ctrl / Alt with a digit,
        /// an arrow or Enter). Retail ignores a digit pressed for Attack and goes on waiting (local LSB, 2026-12-20, #1484).
        /// </summary>
        public static bool IsAssignable(KeyboardFunction function, GordianKey key) => IsAssignable(key)
            && (function.Use != KeyboardKeyUse.CtrlAlt || !InputState.IsMacroPaletteKey(key, InputModifiers.Control));

        /// <summary>
        /// Whether the function can take the key in <paramref name="profile"/>, resolved at its Keyboard Size: a compact size's
        /// fixed keys (the arrows, Enter, Page Up, the keypad ones) keep their use without a modifier, as on retail, whose rows
        /// pass over them (local LSB, 2026-12-22, #1543). M, a letter, can move, and so can a fixed key that lost its use to a
        /// change at Full, since a changed key counts at every size.
        /// </summary>
        public static bool IsAssignable(InputProfile profile, KeyboardFunction function, InputChord key) => IsAssignable(function, key.Key)
            && (profile.KeyboardLayout is not { Mode: KeyboardMode.Compact1 or KeyboardMode.Compact2 }
                || !CompactFixedKeys.TryGetValue(key.Key, out var actions) || IsCharacterKey(key.Key)
                || function.ChordsFor(key).All(c => c.Modifiers != InputModifiers.None)
                || !actions.All(a => profile.GetChords(a).Contains(new InputChord(key.Key))));

        /// <summary>
        /// The keys a row takes without Confirm, as retail's do: letters, digits and punctuation. Retail passed over the slash,
        /// Tab, F5, Page Up and the keypad (local LSB, 2026-12-22, #1543); in GordianXI those that
        /// aren't a compact size's fixed keys go through Confirm.
        /// </summary>
        public static bool IsCharacterKey(GordianKey key) => key is (>= GordianKey.A and <= GordianKey.Z) or (>= GordianKey.D0 and <= GordianKey.D9)
            or GordianKey.OemTilde or GordianKey.OemMinus or GordianKey.OemPlus or GordianKey.OemOpenBracket or GordianKey.OemCloseBracket
            or GordianKey.OemBackslash or GordianKey.OemSemicolon or GordianKey.OemQuotes or GordianKey.OemComma or GordianKey.OemPeriod;

        /// <summary>A key's short name for the list ("Ctrl+1", "Num 8", "Page Up").</summary>
        public static string KeyName(InputChord chord)
        {
            string prefix = (chord.Modifiers.HasFlag(InputModifiers.Control) ? "Ctrl+" : string.Empty)
                + (chord.Modifiers.HasFlag(InputModifiers.Alt) ? "Alt+" : string.Empty)
                + (chord.Modifiers.HasFlag(InputModifiers.Shift) ? "Shift+" : string.Empty);
            var key = chord.Key;
            string name = key switch
            {
                >= GordianKey.D0 and <= GordianKey.D9 => ((int)(key - GordianKey.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture),
                >= GordianKey.NumPad0 and <= GordianKey.NumPad9 => "Num " + (int)(key - GordianKey.NumPad0),
                GordianKey.NumPadAdd => "Num +",
                GordianKey.NumPadSubtract => "Num -",
                GordianKey.NumPadMultiply => "Num *",
                GordianKey.NumPadDivide => "Num /",
                GordianKey.NumPadDecimal => "Num .",
                GordianKey.NumPadEnter => "Num Enter",
                GordianKey.PageUp => "Page Up",
                GordianKey.PageDown => "Page Down",
                GordianKey.OemMinus => "-",
                GordianKey.OemPlus => "=",
                GordianKey.OemTilde => "`",
                GordianKey.OemBackslash => "\\",
                GordianKey.OemSemicolon => ";",
                GordianKey.OemQuotes => "'",
                GordianKey.OemSlash => "/",
                GordianKey.OemPeriod => ".",
                GordianKey.OemComma => ",",
                GordianKey.OemOpenBracket => "[",
                GordianKey.OemCloseBracket => "]",
                _ => key.ToString(),
            };
            return prefix + name;
        }

        /// <summary>
        /// The keys that keep their use at the compact Keyboard Sizes beside the key a row shows. Retail walked with keypad
        /// 8/2/4/6 while its Movement window listed only W/S/A/D (local LSB, 2026-12-13, #1039), and turned the camera with the
        /// arrows, zoomed with Page Up / Down and selected the log with keypad + while it listed I/K/J/L, the period and comma and
        /// F (2026-12-22, #1543). Space, M and keypad / are GordianXI's.
        /// </summary>
        private static readonly Dictionary<GordianKey, InputAction[]> CompactFixedKeys = new()
        {
            [GordianKey.NumPad8] = new[] { InputAction.MoveForward },
            [GordianKey.NumPad2] = new[] { InputAction.MoveBackward },
            [GordianKey.NumPad4] = new[] { InputAction.TurnLeft },
            [GordianKey.NumPad6] = new[] { InputAction.TurnRight },
            [GordianKey.Up] = new[] { InputAction.MenuUp, InputAction.CameraPitchUp },
            [GordianKey.Down] = new[] { InputAction.MenuDown, InputAction.CameraPitchDown },
            [GordianKey.Left] = new[] { InputAction.MenuLeft, InputAction.CameraYawLeft },
            [GordianKey.Right] = new[] { InputAction.MenuRight, InputAction.CameraYawRight },
            [GordianKey.PageUp] = new[] { InputAction.CameraZoomIn },
            [GordianKey.PageDown] = new[] { InputAction.CameraZoomOut },
            [GordianKey.Enter] = new[] { InputAction.Confirm },
            [GordianKey.NumPadEnter] = new[] { InputAction.Confirm },
            [GordianKey.Space] = new[] { InputAction.Confirm },
            [GordianKey.Escape] = new[] { InputAction.Cancel },
            [GordianKey.NumPadSubtract] = new[] { InputAction.OpenMenu },
            [GordianKey.M] = new[] { InputAction.OpenMenu },
            [GordianKey.NumPadAdd] = new[] { InputAction.CycleLogWindow },
            [GordianKey.NumPadDivide] = new[] { InputAction.ToggleWalkRun },
        };

        /// <summary>
        /// Whether an action's key is a fixed one at the profile's compact size (<see cref="CompactFixedKeys"/>): the rows don't
        /// show it, and assigning a row's key leaves it bound (M apart, once it is the row's only key).
        /// </summary>
        private static bool IsFixed(InputProfile profile, InputAction action, InputChord chord) =>
            profile.KeyboardLayout is { Mode: KeyboardMode.Compact1 or KeyboardMode.Compact2 } && chord.Modifiers == InputModifiers.None
            && CompactFixedKeys.TryGetValue(chord.Key, out var actions) && actions.Contains(action);

        private static bool IsKeyboard(InputChord chord) => !chord.IsEmpty && !chord.IsGamepadChord && !chord.IsMouseChord && chord.Key != GordianKey.None;
    }
}
