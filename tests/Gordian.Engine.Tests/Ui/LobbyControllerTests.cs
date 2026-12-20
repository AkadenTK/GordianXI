// tests/Gordian.Engine.Tests/Ui/LobbyControllerTests.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Gordian.Core.Network.LandSandBoat;
using Gordian.Core.Network.Lobby;
using Gordian.Core.Resources.Tables;
using Gordian.Engine.Ui.Lobby;
using Gordian.Tests.Shared;
using Xunit;

namespace Gordian.Engine.Tests.Ui
{
    public class LobbyControllerTests
    {
        internal sealed class FakeBackend : ILobbyBackend
        {
            public List<LobbyCharacter> List { get; } = new();
            public IReadOnlyList<LobbyCharacter> Characters => List;
            public bool IsConnected { get; set; } = true;
            public Func<LobbyCharacter, Task<MapSessionTicket>>? OnSelect { get; set; }
            public Func<LobbyCharacter, Task>? OnDelete { get; set; }
            public Func<LobbyCharacter, LobbyCharacterCreation, Task>? OnCreate { get; set; }
            public Func<string, Task>? OnCheckName { get; set; }
            public Func<LobbyCharacter, string, Task<MapSessionTicket>>? OnRename { get; set; }
            public List<string> Calls { get; } = new();

            public Task<IReadOnlyList<LobbyCharacter>> RefreshCharactersAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<LobbyCharacter>>(List);
            public Task<IReadOnlyList<LobbyWorld>> GetWorldsAsync(CancellationToken ct = default)
            {
                Calls.Add("worlds");
                return Task.FromResult<IReadOnlyList<LobbyWorld>>(new[] { new LobbyWorld(0x20, "Gordian") });
            }
            public Task CheckNameAsync(LobbyCharacter freeSlot, string name, string worldName, CancellationToken ct = default)
            {
                Calls.Add($"check {name} {worldName}");
                return OnCheckName?.Invoke(name) ?? Task.CompletedTask;
            }
            public Task CreateCharacterAsync(LobbyCharacter freeSlot, LobbyCharacterCreation creation, CancellationToken ct = default)
            {
                Calls.Add($"create {creation.Name}");
                return OnCreate?.Invoke(freeSlot, creation) ?? Task.CompletedTask;
            }
            public Task DeleteCharacterAsync(LobbyCharacter character, CancellationToken ct = default)
            {
                Calls.Add($"delete {character.Name}");
                return OnDelete?.Invoke(character) ?? Task.CompletedTask;
            }
            public Task<MapSessionTicket> RenameAndSelectAsync(LobbyCharacter character, string newName, CancellationToken ct = default)
            {
                Calls.Add($"rename {character.Name} {newName}");
                return OnRename?.Invoke(character, newName) ?? Task.FromResult(new MapSessionTicket { CharacterName = newName });
            }
            public Task<MapSessionTicket> SelectCharacterAsync(LobbyCharacter character, CancellationToken ct = default)
            {
                Calls.Add($"select {character.Name}");
                return OnSelect?.Invoke(character) ?? Task.FromResult(new MapSessionTicket { CharacterName = character.Name, CharacterId = character.ContentId });
            }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        internal static LobbyCharacter Character(int slot, string name, bool rename = false) =>
            new(slot, (uint)(1000 + slot), (uint)(1000 + slot), 0, 1, rename, false, name, "Gordian", 1, 1, 0, 1, 0, 0, 1, 230, default, default);

        internal static LobbyCharacter Free(int slot) =>
            new(slot, 0, 0, 0, 1, false, false, string.Empty, string.Empty, 0, 0, 0, 0, 0, 0, 0, 0, default, default);

        internal static FakeBackend Backend(params LobbyCharacter[] characters)
        {
            var backend = new FakeBackend();
            backend.List.AddRange(characters);
            return backend;
        }

        /// <summary>
        /// Waits for the controller's background requests to finish: on the request task itself, not a time budget (#609;
        /// a 2-second poll failed in full test runs under load, when the thread pool was slow to start the request). The
        /// one-minute bound only keeps a hung request from hanging the run.
        /// </summary>
        internal static void WaitIdle(LobbyController lobby)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(1);
            while (true)
            {
                Task request = lobby.PendingRequest;
                TimeSpan left = deadline - DateTime.UtcNow;
                Assert.True(left > TimeSpan.Zero && request.Wait(left), "the lobby request did not finish");
                if (!lobby.IsBusy && ReferenceEquals(request, lobby.PendingRequest)) return; // no request started after it
            }
        }

        [Fact]
        public void MainMenu_NavigatesInScreenOrderAndWraps()
        {
            var lobby = new LobbyController(Backend(Character(1, "Knot")), null, null, showLicence: false);
            Assert.Equal(LobbyScreen.MainMenu, lobby.Screen);
            Assert.Equal(LobbyController.SelectButton, lobby.MainMenu!.SelectedButtonId);
            lobby.HandleInput(LobbyInput.Down);
            Assert.Equal(LobbyController.CreateButton, lobby.MainMenu.SelectedButtonId);
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down);
            Assert.Equal(LobbyController.ConfigButton, lobby.MainMenu.SelectedButtonId);
            lobby.HandleInput(LobbyInput.Down);
            Assert.Equal(LobbyController.BackButton, lobby.MainMenu.SelectedButtonId);
            lobby.HandleInput(LobbyInput.Down);
            Assert.Equal(LobbyController.SelectButton, lobby.MainMenu.SelectedButtonId);
            lobby.HandleInput(LobbyInput.Up);
            Assert.Equal(LobbyController.BackButton, lobby.MainMenu.SelectedButtonId);
        }

        [Fact]
        public void Licence_AcceptShowsTheTitleMenu()
        {
            var lobby = new LobbyController(Backend(Character(1, "Knot")), null, null);
            Assert.True(lobby.IsLicencePending);
            Assert.Equal(LobbyController.LicencePromptMenu, lobby.Prompt!.Menu.Name);
            Assert.Equal(LobbyController.PromptFirstButton, lobby.Prompt.Menu.SelectedButtonId); // Accept
            lobby.HandleInput(LobbyInput.Down); // the title menu does not take input yet
            Assert.Equal(LobbyController.SelectButton, lobby.MainMenu!.SelectedButtonId);
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.False(lobby.IsLicencePending);
            Assert.Null(lobby.Prompt);
            Assert.Equal(LobbyScreen.MainMenu, lobby.Screen);
        }

        /// <summary>
        /// #1385: the player's Accept raises LicenceAccepted (so waiting screens can accept too); AcceptLicence opens the
        /// title menu without raising it, and does nothing once the page is gone.
        /// </summary>
        [Fact]
        public void Licence_AcceptRaisesTheEvent_AcceptLicenceDoesNot()
        {
            var shown = new LobbyController(Backend(Character(1, "Knot")), null, null);
            var waiting = new LobbyController(Backend(Character(1, "Gordian")), null, null);
            using var raised = new System.Threading.ManualResetEventSlim();
            int waitingRaised = 0;
            shown.LicenceAccepted += raised.Set;
            waiting.LicenceAccepted += () => System.Threading.Interlocked.Increment(ref waitingRaised);

            shown.HandleInput(LobbyInput.Confirm);
            Assert.True(raised.Wait(TimeSpan.FromSeconds(10)));

            waiting.AcceptLicence();
            Assert.False(waiting.IsLicencePending);
            Assert.Null(waiting.Prompt);
            Assert.Equal(LobbyScreen.MainMenu, waiting.Screen);
            waiting.AcceptLicence();
            Assert.Equal(LobbyScreen.MainMenu, waiting.Screen);
            Assert.Equal(0, System.Threading.Volatile.Read(ref waitingRaised));
        }

        [Fact]
        public void Licence_DeclineLeavesTheLobby()
        {
            var lobby = new LobbyController(Backend(Character(1, "Knot")), null, null);
            bool closed = false;
            lobby.Closed += _ => closed = true;
            lobby.HandleInput(LobbyInput.Right); // Decline
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.True(closed);
            Assert.Equal(LobbyScreen.Closed, lobby.Screen);
        }

        [Fact]
        public void Preview_StandsAlive()
        {
            var preview = new LobbyPreview();
            preview.Show(Character(1, "Knot"));
            Assert.Equal(100, preview.Entity!.Hpp);
            Assert.Equal(Gordian.Core.Animation.AnimationCategory.Idle,
                Gordian.Engine.Animation.AnimationStateClassifier.Classify(preview.Entity, false, isLocalPlayer: true));
        }

        [Fact]
        public void Preview_CarriesTheChosenSize()
        {
            var preview = new LobbyPreview();
            preview.Show(new LobbyCharacterCreation("Big", 8, 0, 0, 1, Size: 2, 0));
            Assert.Equal(2, preview.Entity!.GraphSize);
            preview.Show(new LobbyCharacterCreation("Big", 8, 0, 0, 1, Size: 0, 0)); // a size change rebuilds the preview
            Assert.Equal(0, preview.Entity!.GraphSize);
        }

        [Fact]
        public void Back_ClosesTheLobby()
        {
            var lobby = new LobbyController(Backend(Character(1, "Knot")), null, null, showLicence: false);
            string? reason = "unset";
            lobby.Closed += r => reason = r;
            lobby.HandleInput(LobbyInput.Up); // Back
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(LobbyScreen.Closed, lobby.Screen);
            Assert.Null(reason);
        }

        [Fact]
        public void List_StartsOnTheFirstCharacterAndWalksFreeRows()
        {
            var lobby = new LobbyController(Backend(Free(1), Character(2, "Knot"), Free(3), Character(4, "Blm")), null, null, showLicence: false);
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(LobbyScreen.CharacterList, lobby.Screen);
            Assert.Equal(2, lobby.CharacterList!.SelectedButtonId);
            Assert.Equal("Knot", lobby.PreviewCharacter!.Name);
            lobby.HandleInput(LobbyInput.Down); // a free row, as in retail: the last character stays on show
            Assert.Equal(3, lobby.CharacterList.SelectedButtonId);
            Assert.Equal("Knot", lobby.PreviewCharacter!.Name);
            lobby.HandleInput(LobbyInput.Confirm); // and Confirm does nothing there
            Assert.Null(lobby.Prompt);
            Assert.False(lobby.IsBusy);
            lobby.HandleInput(LobbyInput.Down);
            Assert.Equal("Blm", lobby.PreviewCharacter!.Name);
            lobby.HandleInput(LobbyInput.Cancel);
            Assert.Equal(LobbyScreen.MainMenu, lobby.Screen);
            Assert.Null(lobby.PreviewCharacter);
        }

        [Fact]
        public void Select_RaisesTheTicket()
        {
            var backend = Backend(Character(1, "Knot"));
            var lobby = new LobbyController(backend, null, null, showLicence: false);
            MapSessionTicket? ticket = null;
            lobby.CharacterSelected += t => ticket = t;
            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            Assert.Equal("Knot", ticket?.CharacterName);
            Assert.Equal(LobbyScreen.Entering, lobby.Screen);
            Assert.Contains("select Knot", backend.Calls);
        }

        [Fact]
        public void Select_RefusedShowsTheErrorAndReturnsToTheList()
        {
            var backend = Backend(Character(1, "Knot"));
            backend.OnSelect = _ => Task.FromException<MapSessionTicket>(LobbyRequestException.FromServer("select", LobbyErrorCode.CharacterAlreadyLoggedIn));
            var lobby = new LobbyController(backend, null, null, showLicence: false);
            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            Assert.NotNull(lobby.Prompt);
            Assert.Contains(lobby.Prompt!.Lines, l => l.Contains("3201"));
            lobby.HandleInput(LobbyInput.Confirm); // OK
            Assert.Null(lobby.Prompt);
            Assert.Equal(LobbyScreen.CharacterList, lobby.Screen);
        }

        [Fact]
        public void Select_LostConnectionClosesAfterTheMessage()
        {
            var backend = Backend(Character(1, "Knot"));
            backend.OnSelect = _ =>
            {
                backend.IsConnected = false;
                return Task.FromException<MapSessionTicket>(new LobbyRequestException("select", 0, "connection lost"));
            };
            var lobby = new LobbyController(backend, null, null, showLicence: false);
            string? reason = null;
            lobby.Closed += r => reason = r;
            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            Assert.NotNull(lobby.Prompt);
            lobby.HandleInput(LobbyInput.Cancel);
            Assert.Equal(LobbyScreen.Closed, lobby.Screen);
            Assert.Equal("connection lost", reason);
        }

        private static LobbyController OpenCreation(FakeBackend backend)
        {
            var lobby = new LobbyController(backend, null, null, showLicence: false);
            lobby.HandleInput(LobbyInput.Down); // Create Character
            lobby.HandleInput(LobbyInput.Confirm);
            return lobby;
        }

        [Fact]
        public void Create_WalksTheStepsWithALivePreviewAndCreatesThenPlays()
        {
            var backend = Backend(Character(1, "Knot"), Free(2), Free(3));
            backend.OnCreate = (slot, creation) =>
            {
                backend.List[slot.Slot - 1] = Character(slot.Slot, creation.Name) with { Race = creation.Race, Face = creation.CombinedFace };
                return Task.CompletedTask;
            };
            var lobby = OpenCreation(backend);
            MapSessionTicket? ticket = null;
            lobby.CharacterSelected += t => ticket = t;

            Assert.Equal(LobbyScreen.Creation, lobby.Screen);
            Assert.Equal(LobbyCreationStep.Race, lobby.CreationStep);
            Assert.Equal(1, lobby.PreviewCreation.Race);
            for (int i = 0; i < 6; i++) lobby.HandleInput(LobbyInput.Down);
            Assert.Equal(7, lobby.PreviewCreation.Race); // Mithra under the cursor shows before it is chosen
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(LobbyCreationStep.Face, lobby.CreationStep);
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Confirm); // face 3 (index 2)
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Confirm); // hair B
            lobby.HandleInput(LobbyInput.Left); // back to hair: the page arrow
            Assert.Equal(LobbyCreationStep.Hair, lobby.CreationStep);
            Assert.Equal(2, lobby.CreationMenu!.SelectedButtonId); // keeps the choice
            lobby.HandleInput(LobbyInput.Right); // forward again with it
            lobby.HandleInput(LobbyInput.Confirm); // size small (the default)
            lobby.HandleInput(LobbyInput.Up);
            lobby.HandleInput(LobbyInput.Confirm); // job: up from Warrior wraps to Thief
            Assert.Equal(LobbyCreationStep.Name, lobby.CreationStep);

            lobby.HandleText("ab");
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.NotNull(lobby.Prompt); // too short: FFXI-3110
            Assert.Contains(lobby.Prompt!.Lines, l => l.Contains("3110"));
            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleText("CDE1f");
            Assert.Equal("Abcdef", lobby.NameText); // letters only, retail case
            lobby.HandleInput(LobbyInput.Backspace);
            Assert.Equal("Abcde", lobby.NameText);
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            Assert.Equal(LobbyCreationStep.World, lobby.CreationStep);
            Assert.Equal("Gordian", Assert.Single(lobby.Worlds).Name);

            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            Assert.Contains("check Abcde Gordian", backend.Calls);
            Assert.Equal(LobbyCreationStep.Nation, lobby.CreationStep);
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Confirm); // Windurst
            var look = lobby.PreviewCreation;
            Assert.Equal((7, 2, 1, 0, 6, 2), (look.Race, look.Face, look.Hair, look.Size, look.MainJob, look.Nation));
            Assert.NotNull(lobby.Prompt); // Register "Abcde" and begin play?
            Assert.Equal(LobbyController.PromptSecondButton, lobby.Prompt!.Menu.SelectedButtonId); // No
            lobby.HandleInput(LobbyInput.Cancel); // the Cancel key does nothing
            Assert.NotNull(lobby.Prompt);
            lobby.HandleInput(LobbyInput.Confirm); // No: back on the nation step, the choice kept
            Assert.Null(lobby.Prompt);
            Assert.Equal((LobbyCreationStep.Nation, 3), (lobby.CreationStep, lobby.CreationMenu!.SelectedButtonId));
            Assert.DoesNotContain(backend.Calls, c => c.StartsWith("create"));

            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Left); // Yes
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            Assert.Contains("create Abcde", backend.Calls);
            Assert.DoesNotContain("select Abcde", backend.Calls); // waits for the OK of "Player data registered."
            Assert.Equal(LobbyController.OkPromptMenu, lobby.Prompt!.Menu.Name);
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            Assert.Contains("select Abcde", backend.Calls);
            Assert.Equal("Abcde", ticket?.CharacterName);
            Assert.Equal(LobbyScreen.Entering, lobby.Screen);
        }

        [Fact]
        public void Create_TakenNameGoesBackToTheNameStep()
        {
            var backend = Backend(Character(1, "Knot"), Free(2));
            backend.OnCheckName = _ => Task.FromException(LobbyRequestException.FromServer("name check", LobbyErrorCode.CharacterNameUnavailable));
            var lobby = OpenCreation(backend);
            for (int i = 0; i < 5; i++) lobby.HandleInput(LobbyInput.Confirm); // race .. job with the defaults
            lobby.HandleText("knot");
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            lobby.HandleInput(LobbyInput.Confirm); // the world
            WaitIdle(lobby);
            Assert.Contains(lobby.Prompt!.Lines, l => l.Contains("3313"));
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(LobbyCreationStep.Name, lobby.CreationStep);
            Assert.DoesNotContain(backend.Calls, c => c.StartsWith("create"));
        }

        [Fact]
        public void Create_WithoutAFreeSlotSaysSo()
        {
            var lobby = OpenCreation(Backend(Character(1, "Knot")));
            Assert.Equal(LobbyScreen.MainMenu, lobby.Screen);
            Assert.NotNull(lobby.Prompt);
        }

        [Fact]
        public void Create_CancelWalksBackToTheTitleMenu()
        {
            var lobby = OpenCreation(Backend(Free(1)));
            lobby.HandleInput(LobbyInput.Confirm); // race -> face
            lobby.HandleInput(LobbyInput.Cancel);
            Assert.Equal(LobbyCreationStep.Race, lobby.CreationStep);
            lobby.HandleInput(LobbyInput.Cancel);
            Assert.Equal(LobbyScreen.MainMenu, lobby.Screen);
        }

        /// <summary>Walks an open creation from the race step to the nation step with the values it holds.</summary>
        private static void WalkToNation(LobbyController lobby, string name = "")
        {
            for (int i = 0; i < 5; i++) lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(LobbyCreationStep.Name, lobby.CreationStep);
            lobby.HandleText(name);
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            lobby.HandleInput(LobbyInput.Confirm); // the world
            WaitIdle(lobby);
            Assert.Equal(LobbyCreationStep.Nation, lobby.CreationStep);
        }

        /// <summary>#1470: Cancel goes nation to race, world to name, name to job, and leaving keeps every choice and the name.</summary>
        [Fact]
        public void Create_CancelKeepsTheChoices()
        {
            var lobby = OpenCreation(Backend(Free(1)));
            lobby.HandleInput(LobbyInput.Down); // Hume female
            WalkToNation(lobby, "keeper");
            lobby.HandleInput(LobbyInput.Down); // Bastok
            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Confirm); // No
            lobby.HandleInput(LobbyInput.Cancel);
            Assert.Equal((LobbyCreationStep.Race, 2), (lobby.CreationStep, lobby.CreationMenu!.SelectedButtonId));
            lobby.HandleInput(LobbyInput.Cancel);
            Assert.Equal(LobbyScreen.MainMenu, lobby.Screen);

            lobby.HandleInput(LobbyInput.Confirm); // Create Character again
            Assert.Equal((LobbyCreationStep.Race, 2), (lobby.CreationStep, lobby.CreationMenu!.SelectedButtonId));
            for (int i = 0; i < 5; i++) lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(("Keeper", 6), (lobby.NameText, lobby.NameCaret));
            lobby.HandleInput(LobbyInput.Cancel);
            Assert.Equal(LobbyCreationStep.Job, lobby.CreationStep);
            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            lobby.HandleInput(LobbyInput.Cancel);
            Assert.Equal(LobbyCreationStep.Name, lobby.CreationStep);
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            Assert.Equal((LobbyCreationStep.Nation, 2), (lobby.CreationStep, lobby.CreationMenu!.SelectedButtonId));
        }

        /// <summary>#1470: the new character gone again before it could enter (deleted elsewhere): the title menu, not a step with no window.</summary>
        [Fact]
        public void Create_WhenTheNewCharacterIsGone_ShowsTheTitle()
        {
            var backend = Backend(Free(1));
            backend.OnCreate = (slot, creation) =>
            {
                backend.List[0] = Character(slot.Slot, creation.Name);
                return Task.CompletedTask;
            };
            backend.OnSelect = _ =>
            {
                backend.List[0] = Free(1);
                return Task.FromException<MapSessionTicket>(new LobbyRequestException("select", 0, "gone"));
            };
            var lobby = OpenCreation(backend);
            WalkToNation(lobby, "newcomer");
            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Left);
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            lobby.HandleInput(LobbyInput.Confirm); // "Player data registered."
            WaitIdle(lobby);
            lobby.HandleInput(LobbyInput.Confirm); // the error
            Assert.Equal(LobbyScreen.MainMenu, lobby.Screen);
        }

        /// <summary>#1470: a creation the server refuses (the name taken since its check) goes back to the name, the choices kept.</summary>
        [Fact]
        public void Create_Refused_GoesBackToTheName()
        {
            var backend = Backend(Free(1));
            backend.OnCreate = (_, _) => Task.FromException(LobbyRequestException.FromServer("create", LobbyErrorCode.CharacterNameUnavailable));
            var lobby = OpenCreation(backend);
            lobby.HandleInput(LobbyInput.Down); // Hume female
            WalkToNation(lobby, "taken");
            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Left);
            lobby.HandleInput(LobbyInput.Confirm); // Yes
            WaitIdle(lobby);
            Assert.Contains(lobby.Prompt!.Lines, l => l.Contains("3313"));
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal((LobbyCreationStep.Name, "Taken", 2), (lobby.CreationStep, lobby.NameText, lobby.PreviewCreation.Race));
        }

        /// <summary>#1470: a created character that cannot enter the game is on the list, and the next creation starts afresh.</summary>
        [Fact]
        public void Create_WhenTheNewCharacterCannotEnter_ShowsTheListAndResetsTheChoices()
        {
            var backend = Backend(Free(1), Free(2));
            backend.OnCreate = (slot, creation) =>
            {
                backend.List[slot.Slot - 1] = Character(slot.Slot, creation.Name);
                return Task.CompletedTask;
            };
            backend.OnSelect = _ => Task.FromException<MapSessionTicket>(LobbyRequestException.FromServer("select", LobbyErrorCode.CharacterAlreadyLoggedIn));
            var lobby = OpenCreation(backend);
            lobby.HandleInput(LobbyInput.Down);
            WalkToNation(lobby, "newcomer");
            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Left);
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            lobby.HandleInput(LobbyInput.Confirm); // "Player data registered."
            WaitIdle(lobby);
            Assert.Contains(lobby.Prompt!.Lines, l => l.Contains("3201"));
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(LobbyScreen.CharacterList, lobby.Screen);
            Assert.Equal("Newcomer", lobby.PreviewCharacter!.Name);

            lobby.HandleInput(LobbyInput.Cancel);
            lobby.HandleInput(LobbyInput.Confirm); // Create Character
            Assert.Equal(1, lobby.CreationMenu!.SelectedButtonId);
            Assert.Equal((1, 0, string.Empty), (lobby.PreviewCreation.Race, lobby.PreviewCreation.Size, lobby.NameText));
        }

        [Fact]
        public void Rename_AsksForANewNameThenPlays()
        {
            var backend = Backend(Character(1, "Badname", rename: true));
            var lobby = new LobbyController(backend, null, null, showLicence: false);
            MapSessionTicket? ticket = null;
            lobby.CharacterSelected += t => ticket = t;
            lobby.HandleInput(LobbyInput.Confirm); // list
            lobby.HandleInput(LobbyInput.Confirm); // the character: rename required
            Assert.NotNull(lobby.Prompt);
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(LobbyCreationStep.Name, lobby.CreationStep);
            Assert.True(lobby.IsRenaming);
            lobby.HandleText("goodname");
            lobby.HandleInput(LobbyInput.Confirm);
            WaitIdle(lobby);
            Assert.Contains("rename Badname Goodname", backend.Calls);
            Assert.Equal("Goodname", ticket?.CharacterName);
        }

        /// <summary>#1470: a rename types its own name; cancelled, the next creation still has the name typed before it.</summary>
        [Fact]
        public void Rename_Cancelled_KeepsTheCreationsName()
        {
            var lobby = new LobbyController(Backend(Character(1, "Badname", rename: true), Free(2)), null, null, showLicence: false);
            void StartCreation()
            {
                lobby.Activate(lobby.ActiveMenu!, LobbyController.CreateButton);
                WaitIdle(lobby);
            }

            StartCreation();
            for (int i = 0; i < 5; i++) lobby.HandleInput(LobbyInput.Confirm); // race to job
            Assert.Equal(LobbyCreationStep.Name, lobby.CreationStep);
            lobby.HandleText("Newname");
            for (int i = 0; i < 6; i++) lobby.HandleInput(LobbyInput.Cancel); // name back to the title
            Assert.Equal(LobbyScreen.MainMenu, lobby.Screen);

            lobby.Activate(lobby.ActiveMenu!, LobbyController.SelectButton);
            lobby.HandleInput(LobbyInput.Confirm); // rename required
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.True(lobby.IsRenaming);
            Assert.Equal(string.Empty, lobby.NameText);
            lobby.HandleText("other");
            lobby.HandleInput(LobbyInput.Cancel);
            Assert.Equal(LobbyScreen.CharacterList, lobby.Screen);
            lobby.HandleInput(LobbyInput.Cancel);

            StartCreation();
            Assert.Equal("Newname", lobby.NameText);
        }

        private static LobbyController OpenDeleteList(FakeBackend backend)
        {
            var lobby = new LobbyController(backend, null, null, showLicence: false);
            lobby.HandleInput(LobbyInput.Down);
            lobby.HandleInput(LobbyInput.Down); // Delete Character
            lobby.HandleInput(LobbyInput.Confirm);
            return lobby;
        }

        /// <summary>Steps the lobby's deletion countdown one second at a time.</summary>
        private sealed class Countdown
        {
            private readonly SemaphoreSlim _ticks = new(0), _waiting = new(0);

            public Countdown(LobbyController lobby) => lobby.DeleteCountdownTick = () =>
            {
                _waiting.Release();
                return _ticks.WaitAsync();
            };

            /// <summary>Lets <paramref name="seconds"/> pass; on return the countdown waits for the next second.</summary>
            public void Pass(int seconds)
            {
                for (int i = 0; i < seconds; i++)
                {
                    _ticks.Release();
                    Assert.True(_waiting.Wait(TimeSpan.FromMinutes(1)), "the countdown did not go on");
                }
            }

            /// <summary>Waits for the countdown to start.</summary>
            public void Started() => Assert.True(_waiting.Wait(TimeSpan.FromMinutes(1)), "no countdown");

            /// <summary>Lets the next second pass with no wait for another (the last, or after a cancel).</summary>
            public void PassLast() => _ticks.Release();
        }

        /// <summary>From the delete list: the character under the cursor, Yes, then Delete with the key held.</summary>
        private static void StartDeleteCountdown(LobbyController lobby)
        {
            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Left);
            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Left);
            lobby.HandleInput(LobbyInput.Confirm, deleteHeld: true);
        }

        private static void FinishDeletion(LobbyController lobby, Countdown countdown)
        {
            countdown.Started();
            countdown.Pass(LobbyController.DeleteCountdownSeconds - 1);
            EndDeletion(lobby, countdown);
        }

        /// <summary>Lets the countdown's last second pass and waits for the deletion it sends.</summary>
        private static void EndDeletion(LobbyController lobby, Countdown countdown)
        {
            var sent = new TaskCompletionSource();
            lobby.Changed += () => { if (lobby.IsBusy) sent.TrySetResult(); };
            countdown.PassLast();
            Assert.True(sent.Task.Wait(TimeSpan.FromMinutes(1)), "no deletion after the countdown");
            WaitIdle(lobby);
        }

        private static FakeBackend DeletingBackend(params LobbyCharacter[] characters)
        {
            var backend = Backend(characters);
            backend.OnDelete = c =>
            {
                backend.List[c.Slot - 1] = Free(c.Slot);
                return Task.CompletedTask;
            };
            return backend;
        }

        /// <summary>#1472: both questions start on No / Cancel, ignore the Cancel key, and Delete answers only with the key held.</summary>
        [Fact]
        public void Delete_AsksTwice_AndTheSecondWantsTheHeldKey()
        {
            var backend = DeletingBackend(Character(1, "Knot"), Character(2, "Blm"));
            var lobby = OpenDeleteList(backend);
            Assert.True(lobby.IsDeleteList);

            lobby.HandleInput(LobbyInput.Confirm); // Knot
            Assert.Equal(LobbyController.YesNoPromptMenu, lobby.Prompt!.Menu.Name);
            Assert.Equal(LobbyController.PromptSecondButton, lobby.Prompt.Menu.SelectedButtonId); // No
            Assert.Contains(lobby.Prompt.Lines, l => l.Contains("Knot"));
            lobby.HandleInput(LobbyInput.Cancel);
            Assert.NotNull(lobby.Prompt);
            lobby.HandleInput(LobbyInput.Confirm); // No
            Assert.Null(lobby.Prompt);

            lobby.HandleInput(LobbyInput.Confirm);
            lobby.HandleInput(LobbyInput.Left);
            lobby.HandleInput(LobbyInput.Confirm); // Yes
            var erase = lobby.Prompt!;
            Assert.Equal(LobbyController.DeletePromptMenu, erase.Menu.Name);
            Assert.Equal(LobbyController.PromptSecondButton, erase.Menu.SelectedButtonId); // Cancel
            lobby.HandleInput(LobbyInput.Cancel);
            lobby.HandleInput(LobbyInput.Left);
            lobby.HandleInput(LobbyInput.Confirm); // Delete without the key
            lobby.Activate(erase.Menu, LobbyController.PromptFirstButton); // nor with the mouse
            Assert.Same(erase, lobby.Prompt);
            lobby.HandleInput(LobbyInput.Right);
            lobby.HandleInput(LobbyInput.Confirm); // Cancel
            Assert.Null(lobby.Prompt);
            Assert.Equal(LobbyScreen.CharacterList, lobby.Screen);
            Assert.DoesNotContain(backend.Calls, c => c.StartsWith("delete"));
        }

        /// <summary>#1472: 30 to 1, one a second; the deletion goes out only at the end and the cursor stays on the emptied row.</summary>
        [Fact]
        public void Delete_CountsDownThenDeletes_AndStaysOnTheEmptiedRow()
        {
            var backend = DeletingBackend(Character(1, "Knot"), Character(2, "Blm"));
            var lobby = OpenDeleteList(backend);
            var countdown = new Countdown(lobby);
            lobby.HandleInput(LobbyInput.Down); // Blm
            StartDeleteCountdown(lobby);
            countdown.Started();
            var window = lobby.Prompt!;
            Assert.Equal(LobbyController.PromptFirstButton, window.Menu.SelectedButtonId); // the cursor is on Delete
            Assert.Contains(window.Lines, l => l.Contains("30"));
            lobby.HandleInput(LobbyInput.Confirm, deleteHeld: true); // which does nothing
            lobby.HandleInput(LobbyInput.Cancel); // nor does the Cancel key
            countdown.Pass(LobbyController.DeleteCountdownSeconds - 1);
            Assert.Same(window, lobby.Prompt);
            Assert.Equal("Deleting in 1.", Assert.Single(window.Lines));
            Assert.DoesNotContain(backend.Calls, c => c.StartsWith("delete"));

            EndDeletion(lobby, countdown);
            Assert.Contains("delete Blm", backend.Calls);
            Assert.Null(lobby.Prompt);
            Assert.Equal(LobbyScreen.CharacterList, lobby.Screen);
            Assert.Equal(2, lobby.CharacterList!.SelectedButtonId);
            Assert.Null(lobby.CharacterInSlot(2));
            Assert.Null(lobby.PreviewCharacter);
        }

        /// <summary>#1472: Cancel, and a lobby that goes out of sight, keep the character whatever the timer does next.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Delete_CountdownCancelled_SendsNothing(bool outOfSight)
        {
            var backend = DeletingBackend(Character(1, "Knot"));
            var lobby = OpenDeleteList(backend);
            var first = new Countdown(lobby);
            StartDeleteCountdown(lobby);
            first.Started();
            first.Pass(LobbyController.DeleteCountdownSeconds - 1);
            if (outOfSight)
            {
                lobby.CancelDeletion();
            }
            else
            {
                lobby.HandleInput(LobbyInput.Right);
                lobby.HandleInput(LobbyInput.Confirm);
            }
            Assert.Null(lobby.Prompt);
            Assert.Equal(LobbyScreen.CharacterList, lobby.Screen);

            // A second countdown is not ended by the first one's last second.
            var second = new Countdown(lobby);
            StartDeleteCountdown(lobby);
            second.Started();
            first.PassLast();
            second.Pass(1);
            Assert.Contains(lobby.Prompt!.Lines, l => l.Contains("29"));
            Assert.DoesNotContain(backend.Calls, c => c.StartsWith("delete"));
        }

        /// <summary>#1472: a countdown that fails closes its window and keeps the character.</summary>
        [Fact]
        public void Delete_CountdownFails_KeepsTheCharacter()
        {
            var backend = DeletingBackend(Character(1, "Knot"));
            var lobby = OpenDeleteList(backend);
            var fail = new TaskCompletionSource();
            lobby.DeleteCountdownTick = () => fail.Task;
            StartDeleteCountdown(lobby);
            Assert.NotNull(lobby.Prompt);
            var closed = new TaskCompletionSource();
            lobby.Changed += () => { if (lobby.Prompt == null) closed.TrySetResult(); };
            fail.SetException(new InvalidOperationException("no timer"));
            Assert.True(closed.Task.Wait(TimeSpan.FromMinutes(1)), "the countdown window stayed up");
            Assert.Equal(LobbyScreen.CharacterList, lobby.Screen);
            Assert.DoesNotContain(backend.Calls, c => c.StartsWith("delete"));
        }

        /// <summary>Lobby tables whose every row names its file and index ("165/71#99"); a <c>%s</c> row also has its argument.</summary>
        private static LobbyTextTables NamedRows() => LobbyTextTables.Load(path =>
        {
            if (path == LobbyTextTables.ErrorTablePath) return null;
            string file = path.Replace('\\', '/').Replace("ROM/", string.Empty).Replace(".DAT", string.Empty);
            return XiStringFileBuilder.Build(Enumerable.Range(0, 300).Select(i => $"{file}#{i}%s").ToArray());
        });

        /// <summary>#1470, #1472: each help line and window reads the DAT row retail shows, from the right table.</summary>
        [Fact]
        public void Texts_ComeFromTheRowsRetailShows()
        {
            var creation = new LobbyController(Backend(Free(1)), null, NamedRows(), showLicence: false);
            creation.HandleInput(LobbyInput.Down);
            creation.HandleInput(LobbyInput.Confirm);
            for (int i = 0; i < 5; i++) creation.HandleInput(LobbyInput.Confirm);
            Assert.Equal((LobbyCreationStep.Name, "159/61#4%s"), (creation.CreationStep, creation.HelpText));
            creation.HandleText("Knot");
            creation.HandleInput(LobbyInput.Confirm);
            WaitIdle(creation);
            Assert.Equal((LobbyCreationStep.World, "97/36#112%s"), (creation.CreationStep, creation.HelpText));

            var lobby = new LobbyController(DeletingBackend(Character(1, "Knot")), null, NamedRows(), showLicence: false)
            {
                DeleteCountdownTick = () => new TaskCompletionSource().Task,
            };
            lobby.Activate(lobby.ActiveMenu!, LobbyController.DeleteButton);
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(new[] { "165/73#41Knot", "165/71#172%s" }, lobby.Prompt!.Lines);
            lobby.Activate(lobby.ActiveMenu!, LobbyController.PromptFirstButton);
            Assert.Equal(new[] { "165/71#186%s", "159/61#11%s", "159/61#12%s", "159/61#13%s" }, lobby.Prompt!.Lines);
            lobby.Activate(lobby.ActiveMenu!, LobbyController.PromptFirstButton, deleteHeld: true);
            Assert.Equal(new[] { "165/73#5530", "165/71#229%s" }, lobby.Prompt!.Lines);
        }

        /// <summary>CancelDeletion leaves every other window alone.</summary>
        [Fact]
        public void CancelDeletion_WithoutACountdownDoesNothing()
        {
            var lobby = OpenDeleteList(Backend(Character(1, "Knot")));
            lobby.CancelDeletion();
            lobby.HandleInput(LobbyInput.Confirm);
            var question = lobby.Prompt;
            lobby.CancelDeletion();
            Assert.NotNull(question);
            Assert.Same(question, lobby.Prompt);
        }

        /// <summary>Retail stays on the list, now empty, after the last character is deleted (2026-12-20).</summary>
        [Fact]
        public void Delete_TheLastCharacterStaysOnTheEmptyList()
        {
            var lobby = OpenDeleteList(DeletingBackend(Character(1, "Knot")));
            var countdown = new Countdown(lobby);
            StartDeleteCountdown(lobby);
            FinishDeletion(lobby, countdown);
            Assert.Equal(LobbyScreen.CharacterList, lobby.Screen);
            lobby.HandleInput(LobbyInput.Confirm); // nobody there
            Assert.Null(lobby.Prompt);
            lobby.HandleInput(LobbyInput.Cancel);
            Assert.Equal(LobbyScreen.MainMenu, lobby.Screen);
        }

        [Fact]
        public void Delete_RefusedByTheServerShowsTheError()
        {
            var backend = Backend(Character(1, "Knot"));
            backend.OnDelete = _ => Task.FromException(LobbyRequestException.FromServer("character deletion", LobbyErrorCode.CouldNotConnectToLobbyServer));
            var lobby = OpenDeleteList(backend);
            var countdown = new Countdown(lobby);
            StartDeleteCountdown(lobby);
            FinishDeletion(lobby, countdown);
            Assert.Contains(lobby.Prompt!.Lines, l => l.Contains("3332"));
            lobby.HandleInput(LobbyInput.Confirm);
            Assert.Equal(LobbyScreen.CharacterList, lobby.Screen);
            Assert.NotNull(lobby.CharacterInSlot(1));
        }

        [Fact]
        public void Mouse_HoverMovesTheCursorAndClickActivates()
        {
            var lobby = new LobbyController(Backend(Character(1, "Knot"), Character(2, "Blm")), null, null, showLicence: false);
            var main = lobby.ActiveMenu!;
            lobby.PointAt(main, LobbyController.DeleteButton);
            Assert.Equal(LobbyController.DeleteButton, main.SelectedButtonId);
            lobby.Activate(main, LobbyController.SelectButton);
            Assert.Equal(LobbyScreen.CharacterList, lobby.Screen);
            var list = lobby.ActiveMenu!;
            lobby.PointAt(list, 5); // a free row takes the cursor too
            Assert.Equal(5, list.SelectedButtonId);
            lobby.PointAt(list, 2);
            Assert.Equal("Blm", lobby.PreviewCharacter!.Name);
            lobby.PointAt(main, LobbyController.BackButton); // not the window taking input
            Assert.Equal(LobbyController.SelectButton, main.SelectedButtonId);
        }
    }
}
