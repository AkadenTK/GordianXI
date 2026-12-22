// src/Gordian.Engine/Ui/Lobby/LobbyController.Creation.cs
using System;
using System.Collections.Generic;
using System.Linq;
using Gordian.Core.Network.LandSandBoat;
using Gordian.Core.Network.Lobby;
using Gordian.Core.Resources.Tables;

namespace Gordian.Engine.Ui.Lobby
{
    /// <summary>The steps of character creation, in the order retail's lobby walks them (2026-12-20, #1470).</summary>
    public enum LobbyCreationStep
    {
        Race,
        Face,
        Hair,
        Size,
        Job,
        Name,
        World,
        Nation,
    }

    /// <summary>
    /// Character creation (#33) and the rename flow: race (<c>chmkrace</c>), face (<c>chmkface</c>), hair (<c>chmkhair</c>),
    /// size (<c>chmksize</c>), job (<c>chmkjobs</c>), the name (<c>chmkname</c>), the world (<c>chmkserv</c> /
    /// <c>worldsel</c>, then the lobby's name check 0x22) and the nation (<c>chmktown</c>), then "Register "Name" and begin
    /// play?", the creation (0x21) and "Player data registered.", after which the new character is selected and the game
    /// starts. The preview shows the choice under the cursor. Retail's Gold World Pass step between the world and the nation
    /// is left out (private servers have none), so a name is checked on the world step.
    /// </summary>
    public sealed partial class LobbyController
    {
        public const string RaceMenu = "chmkrace", FaceMenu = "chmkface", HairMenu = "chmkhair", SizeMenu = "chmksize";
        public const string JobMenu = "chmkjobs", NationMenu = "chmktown", NameField = "chmkname", WorldField = "chmkserv", WorldList = "worldsel";

        /// <summary>Character names: letters only, 3 to 15 of them (LandSandBoat <c>validateCharacterName</c>; the 16-byte field keeps a NUL).</summary>
        public const int MinNameLength = 3, MaxNameLength = 15;

        /// <summary>The client error for a name under three letters (shown as FFXI-3110, ROM/165/70 row 7).</summary>
        public const int NameTooShortError = 110;

        private LobbyCharacter? _freeSlot;
        private LobbyCharacter? _renaming;
        private byte _race = 1, _face, _hair, _size, _job = 1, _nation;
        private int _worldIndex;
        private bool _created;
        private string _keptName = string.Empty;
        private int _caret;

        public LobbyCreationStep CreationStep { get; private set; }

        /// <summary>The step's choice window (race ... nation, or the world list); null on the name step.</summary>
        public LobbyMenu? CreationMenu { get; private set; }

        /// <summary>The name typed so far (first letter upper case, the rest lower case, as retail writes names).</summary>
        public string NameText { get; private set; } = string.Empty;

        /// <summary>The world list (S2C 0x23) once read, for the world step.</summary>
        public IReadOnlyList<LobbyWorld> Worlds { get; private set; } = Array.Empty<LobbyWorld>();

        /// <summary>The world chosen on the world step, or null before it.</summary>
        public LobbyWorld? ChosenWorld { get; private set; }

        /// <summary>The character being renamed (the server's rename flag), shown in the preview; null otherwise.</summary>
        public LobbyCharacter? RenamingCharacter => _renaming;

        public bool IsRenaming => _renaming != null;

        /// <summary>The look being created, with the choice under the cursor applied (the live preview).</summary>
        public LobbyCharacterCreation PreviewCreation
        {
            get
            {
                lock (SyncRoot)
                {
                    byte race = _race, face = _face, hair = _hair, size = _size, job = _job, nation = _nation;
                    if (CreationMenu is { } menu && IsCreationChoice(menu.SelectedButtonId))
                    {
                        byte choice = (byte)menu.SelectedButtonId;
                        switch (CreationStep)
                        {
                            case LobbyCreationStep.Race: race = choice; break;
                            case LobbyCreationStep.Face: face = (byte)(choice - 1); break;
                            case LobbyCreationStep.Hair: hair = (byte)(choice - 1); break;
                            case LobbyCreationStep.Size: size = (byte)(choice - 1); break;
                            case LobbyCreationStep.Job: job = choice; break;
                            case LobbyCreationStep.Nation: nation = (byte)(choice - 1); break;
                        }
                    }
                    return new LobbyCharacterCreation(NameText, race, face, hair, job, size, nation);
                }
            }
        }

        /// <summary>The caret's position in <see cref="NameText"/> (for drawing).</summary>
        public int NameCaret => _caret;

        private static int ChoiceCount(LobbyCreationStep step) => step switch
        {
            LobbyCreationStep.Race => 8,
            LobbyCreationStep.Face => 8,
            LobbyCreationStep.Hair => 2,
            LobbyCreationStep.Size => 3,
            LobbyCreationStep.Job => 6,
            LobbyCreationStep.Nation => 3,
            _ => 0,
        };

        /// <summary>Whether a button of the current step's window is a choice (not a page arrow, not past the world list).</summary>
        private bool IsCreationChoice(int buttonId) =>
            CreationStep == LobbyCreationStep.World ? buttonId >= 1 && buttonId <= Worlds.Count : buttonId >= 1 && buttonId <= ChoiceCount(CreationStep);

        private static string MenuOf(LobbyCreationStep step) => step switch
        {
            LobbyCreationStep.Race => RaceMenu,
            LobbyCreationStep.Face => FaceMenu,
            LobbyCreationStep.Hair => HairMenu,
            LobbyCreationStep.Size => SizeMenu,
            LobbyCreationStep.Job => JobMenu,
            LobbyCreationStep.Nation => NationMenu,
            LobbyCreationStep.World => WorldList,
            _ => string.Empty,
        };

        /// <summary>The button standing for the value chosen so far on a step.</summary>
        private int ButtonOfValue(LobbyCreationStep step) => step switch
        {
            LobbyCreationStep.Race => _race,
            LobbyCreationStep.Face => _face + 1,
            LobbyCreationStep.Hair => _hair + 1,
            LobbyCreationStep.Size => _size + 1,
            LobbyCreationStep.Job => _job,
            LobbyCreationStep.Nation => _nation + 1,
            LobbyCreationStep.World => _worldIndex + 1,
            _ => 0,
        };

        /// <summary>
        /// Opens creation on the race step. As in retail, the choices and the name of a creation the player cancelled are
        /// still there; only a finished creation starts the next one from the defaults.
        /// </summary>
        private void StartCreation()
        {
            _freeSlot = null;
            foreach (var character in _backend.Characters)
            {
                if (character.IsEmpty && character.Status == LobbyCharacter.StatusAvailable && character.Slot is >= 1 and <= ListSlots)
                {
                    _freeSlot = character;
                    break;
                }
            }
            if (_freeSlot == null)
            {
                ShowMessage(SplitLines(Status(LobbyTextTables.CannotCreateMoreCharacters)), null);
                return;
            }
            _renaming = null;
            if (_created)
            {
                _created = false;
                (_race, _face, _hair, _size, _job, _nation, _worldIndex) = (1, 0, 0, 0, 1, 0, 0);
                NameText = string.Empty;
            }
            _caret = NameText.Length;
            ChosenWorld = null;
            Screen = LobbyScreen.Creation;
            GoToStep(LobbyCreationStep.Race);
        }

        private void StartRename(LobbyCharacter character)
        {
            ShowMessage(SplitLines(Status(LobbyTextTables.NeedRename)), () =>
            {
                _renaming = character;
                _freeSlot = null;
                _keptName = NameText;
                NameText = string.Empty;
                _caret = 0;
                Screen = LobbyScreen.Creation;
                GoToStep(LobbyCreationStep.Name);
            });
        }

        private void GoToStep(LobbyCreationStep step)
        {
            // The step's window is made before the step changes, so a failure cannot leave the new step with the old window.
            int selected = ButtonOfValue(step);
            var menu = step is LobbyCreationStep.Name ? null : Menu(MenuOf(step), selected);
            CreationStep = step;
            CreationMenu = menu;
            UpdateHelp();
        }

        private string CreationHelp() => CreationStep switch
        {
            LobbyCreationStep.Race => Status(LobbyTextTables.HelpChooseRace),
            LobbyCreationStep.Face => Status(LobbyTextTables.HelpChooseFace),
            LobbyCreationStep.Hair => Status(LobbyTextTables.HelpChooseHair),
            LobbyCreationStep.Size => Status(LobbyTextTables.HelpChooseSize),
            LobbyCreationStep.Job => Status(LobbyTextTables.HelpChooseJob),
            LobbyCreationStep.Name => _text?.Notice(LobbyTextTables.HelpEnterName) ?? string.Empty,
            LobbyCreationStep.World => _text?.Config(LobbyTextTables.HelpChooseWorld) ?? string.Empty,
            LobbyCreationStep.Nation => Status(LobbyTextTables.HelpChooseNation),
            _ => string.Empty,
        };

        private void HandleCreation(LobbyInput input)
        {
            switch (CreationStep)
            {
                case LobbyCreationStep.Name:
                    HandleNameInput(input);
                    return;
                case LobbyCreationStep.World:
                    HandleWorldInput(input);
                    return;
            }

            var menu = CreationMenu;
            if (menu == null) return;
            switch (input)
            {
                case LobbyInput.Up:
                case LobbyInput.Down:
                    Navigate(menu, input, IsCreationChoice);
                    break;
                case LobbyInput.Left:
                    // The red page arrows: back a step (race .. job; the nation window has none).
                    if (CreationStep is > LobbyCreationStep.Race and <= LobbyCreationStep.Job) GoToStep(CreationStep - 1);
                    break;
                case LobbyInput.Right:
                    if (CreationStep <= LobbyCreationStep.Job) CommitChoice();
                    break;
                case LobbyInput.Confirm:
                    CommitChoice();
                    break;
                case LobbyInput.Cancel:
                    // Retail's nation step goes back to the race step, the choices kept (#1470).
                    if (CreationStep == LobbyCreationStep.Race) LeaveCreation();
                    else GoToStep(CreationStep == LobbyCreationStep.Nation ? LobbyCreationStep.Race : CreationStep - 1);
                    break;
            }
        }

        private void CommitChoice()
        {
            var menu = CreationMenu;
            if (menu == null || !IsCreationChoice(menu.SelectedButtonId)) return;
            byte choice = (byte)menu.SelectedButtonId;
            switch (CreationStep)
            {
                case LobbyCreationStep.Race: _race = choice; break;
                case LobbyCreationStep.Face: _face = (byte)(choice - 1); break;
                case LobbyCreationStep.Hair: _hair = (byte)(choice - 1); break;
                case LobbyCreationStep.Size: _size = (byte)(choice - 1); break;
                case LobbyCreationStep.Job: _job = choice; break;
                case LobbyCreationStep.Nation:
                    _nation = (byte)(choice - 1);
                    AskToRegister();
                    return;
            }
            GoToStep(CreationStep + 1);
        }

        private void LeaveCreation()
        {
            CreationMenu = null;
            if (_renaming != null)
            {
                _renaming = null;
                NameText = _keptName;
                Screen = LobbyScreen.CharacterList;
            }
            else
            {
                Screen = LobbyScreen.MainMenu;
            }
            UpdateHelp();
        }

        /// <summary>Typed text for the name step: letters only, up to 15, written with a capital first letter.</summary>
        public void HandleText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (SyncRoot)
            {
                if (IsBusy || Prompt != null || Screen != LobbyScreen.Creation || CreationStep != LobbyCreationStep.Name) return;
                var name = new System.Text.StringBuilder(NameText);
                foreach (char c in text)
                {
                    if (!char.IsAsciiLetter(c) || name.Length >= MaxNameLength) continue;
                    name.Insert(_caret++, c);
                }
                NameText = NormalizeName(name.ToString());
                Touch();
            }
        }

        /// <summary>Retail's name case: the first letter upper case, the others lower case ("knot" and "KNOT" both become "Knot").</summary>
        public static string NormalizeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            return char.ToUpperInvariant(name[0]) + name[1..].ToLowerInvariant();
        }

        private void HandleNameInput(LobbyInput input)
        {
            switch (input)
            {
                case LobbyInput.Backspace:
                    if (_caret > 0)
                    {
                        NameText = NormalizeName(NameText.Remove(_caret - 1, 1));
                        _caret--;
                    }
                    break;
                case LobbyInput.Left:
                    if (_caret > 0) _caret--;
                    break;
                case LobbyInput.Right:
                    if (_caret < NameText.Length) _caret++;
                    break;
                case LobbyInput.Cancel:
                    if (_renaming != null) LeaveCreation();
                    else GoToStep(LobbyCreationStep.Job);
                    break;
                case LobbyInput.Confirm:
                    ConfirmName();
                    break;
            }
        }

        private void ConfirmName()
        {
            string name = NormalizeName(NameText);
            if (name.Length < MinNameLength)
            {
                var lines = _text?.ErrorLines(NameTooShortError) ?? new[] { $"Error code: FFXI-{NameTooShortError + 3000:D4}" };
                ShowMessage(lines, null);
                return;
            }
            NameText = name;
            if (_renaming is { } character)
            {
                RunRequest(Status(LobbyTextTables.CheckingName), async ct =>
                {
                    var ticket = await _backend.RenameAndSelectAsync(character, name, ct).ConfigureAwait(false);
                    Enter(ticket);
                });
                return;
            }
            RunRequest(Status(LobbyTextTables.AcquiringServerData), async ct =>
            {
                var worlds = await _backend.GetWorldsAsync(ct).ConfigureAwait(false);
                lock (SyncRoot)
                {
                    Worlds = worlds.Take(14).ToList();
                    if (_worldIndex >= Worlds.Count) _worldIndex = 0;
                    GoToStep(LobbyCreationStep.World);
                    Touch();
                }
            });
        }

        private void HandleWorldInput(LobbyInput input)
        {
            var menu = CreationMenu;
            if (menu == null) return;
            switch (input)
            {
                case LobbyInput.Up:
                case LobbyInput.Down:
                    Navigate(menu, input, IsCreationChoice);
                    break;
                case LobbyInput.Cancel:
                    GoToStep(LobbyCreationStep.Name);
                    break;
                case LobbyInput.Confirm:
                    if (!IsCreationChoice(menu.SelectedButtonId)) break;
                    _worldIndex = menu.SelectedButtonId - 1;
                    ChosenWorld = Worlds[_worldIndex];
                    CheckName();
                    break;
            }
        }

        /// <summary>The name and world check (0x22), then the nation step; a refused name goes back to the name step.</summary>
        private void CheckName()
        {
            var slot = _freeSlot!;
            string name = NameText, world = ChosenWorld?.Name ?? string.Empty;
            RunRequest(Status(LobbyTextTables.CheckingNameAndWorldPass), async ct =>
            {
                await _backend.CheckNameAsync(slot, name, world, ct).ConfigureAwait(false);
                lock (SyncRoot)
                {
                    // IsBusy is cleared by RunRequest once the step is up (#514): cleared here first, a reader outside the lock
                    // could see the request done while the window still showed the status line.
                    GoToStep(LobbyCreationStep.Nation);
                    Touch();
                }
            }, onError: () => GoToStep(LobbyCreationStep.Name));
        }

        /// <summary>"Register "Name" and begin play?" over the nation step: No, where the cursor starts, goes back to the step.</summary>
        private void AskToRegister()
        {
            var lines = new List<string> { MenuNoticeTable.Printf(Status(LobbyTextTables.RegisterAndBeginLine1), "Register \"%s\"", NameText) };
            string second = Status(LobbyTextTables.RegisterAndBeginLine2);
            if (second.Length > 0) lines.Add(second);
            ShowChoice(YesNoPromptMenu, lines, yes =>
            {
                if (yes) Create();
            });
        }

        /// <summary>
        /// Creates the character (0x21) and says "Player data registered."; its OK starts the game with the character. A
        /// refusal (the name taken since its check) goes back to the name, the choices kept.
        /// </summary>
        private void Create()
        {
            var slot = _freeSlot!;
            var creation = PreviewCreation with { Name = NameText };
            RunRequest(Status(LobbyTextTables.RegisteringCharacter), async ct =>
            {
                await _backend.CreateCharacterAsync(slot, creation, ct).ConfigureAwait(false);
                var created = _backend.Characters.FirstOrDefault(c => !c.IsEmpty && string.Equals(c.Name, creation.Name, StringComparison.OrdinalIgnoreCase))
                    ?? throw new LobbyRequestException("character creation", 0, $"The new character '{creation.Name}' is not in the refreshed list.");
                lock (SyncRoot)
                {
                    _created = true;
                    string registered = Status(LobbyTextTables.PlayerDataRegistered);
                    ShowMessage(new[] { registered.Length > 0 ? registered : $"\"{creation.Name}\" was created." }, () => Select(created, onError: ShowCreated));
                    Touch();
                }
            }, onError: () => GoToStep(LobbyCreationStep.Name));

            // The character exists but could not enter the game: creation is over, so it is on the character list. Should the
            // list have come back empty, OpenList does nothing and the title menu is up.
            void ShowCreated()
            {
                LeaveCreation();
                OpenList(deleting: false);
            }
        }

        private static IReadOnlyList<string> SplitLines(string text) =>
            string.IsNullOrEmpty(text) ? Array.Empty<string>() : text.Split('\n');
    }
}
