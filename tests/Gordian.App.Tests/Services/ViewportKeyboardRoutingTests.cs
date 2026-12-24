using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Gordian.App.Tests.Graphics;
using Gordian.App.ViewModels;
using Gordian.Core.Network;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Ui;
using Gordian.Core.World;
using Gordian.Engine.Events;
using Gordian.Engine.Input;
using Gordian.Engine.Sessions;
using Gordian.Engine.Ui;
using Gordian.Engine.Ui.Lobby;

namespace Gordian.App.Tests.Services;

[CollectionDefinition("Viewport keyboard routing", DisableParallelization = true)]
public sealed class ViewportKeyboardRoutingCollection;

/// <summary>
/// Headless integration through the real window's registered tunnelling handlers and session.
/// Routed key/text events exercise production ordering without a native renderer, game or server.
/// These tests do not claim native platform event generation or compositor coverage.
/// </summary>
[Collection("Viewport keyboard routing")]
public class ViewportKeyboardRoutingTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(16);

    [Theory]
    [InlineData(Key.B, PhysicalKey.B, "b", KeyModifiers.None, GordianKey.B)]
    [InlineData(Key.P, PhysicalKey.P, "p", KeyModifiers.Control, GordianKey.P)]
    [InlineData(Key.P, PhysicalKey.P, "p", KeyModifiers.Alt, GordianKey.P)]
    public Task FullAssignmentCapture_OwnsTypingAndChatShortcutsUntilRelease(
        Key key, PhysicalKey physical, string text, KeyModifiers modifiers, GordianKey gordianKey) => Run(() =>
    {
        var full = InputProfile.CreateDefault();
        full.KeyboardLayout!.Mode = KeyboardMode.Full;
        var hub = new InputProfileHub(full);
        using var session = Session(hub);
        using var shell = new Shell(session);
        var window = shell.Window;
        var menus = session.ActionService.Menus;
        OpenCapture(menus);

        Down(window, key, physical, text, modifiers);
        Text(window, text); // also inject the text a backend might deliver after the press
        Assert.False(session.Chat.Input.IsOpen);
        Assert.Equal(string.Empty, session.Chat.Input.Text);
        Pump(session);
        Assert.Equal(new[] { new InputChord(gordianKey, Gordian.App.Services.AvaloniaInputMapper.ToInputModifiers(modifiers)) },
            session.Locomotion.Profile.GetChords(InputAction.MoveForward));
        Assert.True(menus.IsCapturingKeyboard); // assignment remains suppressed until release
        Assert.False(session.InputState.IsActionHeld(InputAction.MoveForward));

        Down(window, key, physical, text, modifiers); // native repeat after capture committed
        Text(window, text);
        Pump(session);
        Assert.False(session.Chat.Input.IsOpen);
        Assert.False(session.InputState.IsActionHeld(InputAction.MoveForward));
        Up(window, key, physical);
        Pump(session);
        Assert.False(menus.IsCapturingKeyboard);
        Assert.False(session.InputState.IsKeyHeld(gordianKey));

        menus.CloseAll(); // the open window would take the key again (#1543)
        Down(window, key, physical, text, modifiers);
        Text(window, text);
        Pump(session);
        Assert.False(session.Chat.Input.IsOpen);
        Assert.True(session.InputState.IsActionHeld(InputAction.MoveForward));
        Up(window, key, physical);
        Pump(session);

        // A different, fresh Full typing key must still open a draft and insert only TextInput.
        var fresh = Down(window, Key.X, PhysicalKey.X, "x");
        Assert.False(fresh.Handled);
        Assert.True(session.Chat.Input.IsOpen);
        Assert.Equal(string.Empty, session.Chat.Input.Text);
        Text(window, "x");
        Assert.Equal("x", session.Chat.Input.Text);
        Up(window, Key.X, PhysicalKey.X);
    });

    /// <summary>
    /// A letter pressed over Key Assignment is the pointed row's key: it opens no chat line at Full, and at a compact size
    /// neither moves the pointer (K) nor closes the window (N). With the menus hidden it types as ever (#1543).
    /// </summary>
    [Theory]
    [InlineData(KeyboardMode.Full, Key.U, PhysicalKey.U, "u", GordianKey.U)]
    [InlineData(KeyboardMode.Compact2, Key.K, PhysicalKey.K, "k", GordianKey.K)]
    [InlineData(KeyboardMode.Compact2, Key.N, PhysicalKey.N, "n", GordianKey.N)]
    public Task LetterOverKeyAssignment_GoesToThePointedRow(KeyboardMode mode, Key key, PhysicalKey physical, string text, GordianKey gordianKey) => Run(() =>
    {
        var profile = InputProfile.CreateDefault();
        profile.KeyboardLayout!.Mode = mode;
        using var session = Session(new InputProfileHub(profile));
        using var shell = new Shell(session);
        var menus = session.ActionService.Menus;
        OpenAssignment(menus);
        var list = menus.Top!;

        Down(shell.Window, key, physical, text);
        Text(shell.Window, text);
        session.Locomotion.Update(Tick);
        Up(shell.Window, key, physical);
        session.Locomotion.Update(Tick);
        Assert.False(session.Chat.Input.IsOpen);
        Assert.Same(list, menus.Top);
        Assert.Equal(1, list.SelectedButtonId);
        Assert.Contains(new InputChord(gordianKey), session.Locomotion.Profile.GetChords(InputAction.MoveForward));

        if (mode != KeyboardMode.Full) return;
        session.ActionService.UiVisibility.Hide(StockUiVisibilityState.UserOwner, StockUiElement.Menus);
        Down(shell.Window, Key.X, PhysicalKey.X, "x");
        Assert.True(session.Chat.Input.IsOpen);
    });

    [Fact]
    public Task SharedFullChange_DoesNotReinterpretHeldWUntilReleaseAndFreshPress() => Run(() =>
    {
        var profile = InputProfile.CreateDefault();
        profile.KeyboardLayout!.Mode = KeyboardMode.Compact2;
        var hub = new InputProfileHub(profile);
        using var session = Session(hub);
        using var sibling = Session(hub);
        using var shell = new Shell(session);
        var window = shell.Window;

        Down(window, Key.W, PhysicalKey.W, "w");
        Text(window, "w");
        Pump(session);
        Assert.True(session.InputState.IsKeyHeld(GordianKey.W));
        Assert.True(session.InputState.IsActionHeld(InputAction.MoveForward));
        Assert.False(session.Chat.Input.IsOpen);

        // Exercise the actual shared notification, not a direct call to BlockHeldKeysUntilRelease.
        sibling.ActionService.Menus.SetSetting(StockUiSettingKey.KeyboardSize, 0);
        Assert.Equal(KeyboardMode.Full, session.Locomotion.Profile.KeyboardLayout!.Mode);
        for (int repeat = 0; repeat < 3; repeat++)
        {
            Down(window, Key.W, PhysicalKey.W, "w");
            Text(window, "w");
            Pump(session);
            Assert.False(session.Chat.Input.IsOpen);
            Assert.Equal(string.Empty, session.Chat.Input.Text);
            Assert.True(session.InputState.IsKeyHeld(GordianKey.W));
            Assert.False(session.InputState.IsActionHeld(InputAction.MoveForward));
        }

        Up(window, Key.W, PhysicalKey.W);
        Pump(session);
        Assert.False(session.InputState.IsKeyHeld(GordianKey.W));
        Assert.False(session.Chat.Input.IsOpen);
        var fresh = Down(window, Key.W, PhysicalKey.W, "w");
        Assert.False(fresh.Handled); // Windows must be allowed to produce the ensuing TextInput.
        Assert.True(session.Chat.Input.IsOpen);
        Assert.Equal(string.Empty, session.Chat.Input.Text);
        Text(window, "w");
        Assert.Equal("w", session.Chat.Input.Text);
        Down(window, Key.W, PhysicalKey.W, "w");
        Text(window, "w");
        Assert.Equal("ww", session.Chat.Input.Text); // normal repeat typing in an editor remains valid
        Up(window, Key.W, PhysicalKey.W);
    });

    [Theory]
    [InlineData(KeyboardMode.Compact1)]
    [InlineData(KeyboardMode.Compact2)]
    public Task CompactSpace_OpensChatOverAnOpenMenu(KeyboardMode mode) => Run(() =>
    {
        // Retail opens the chat line on Space over the engaged command menu and every other menu, which stays as it
        // was (#780). Space must not reach the Compact layouts' Confirm.
        using var session = Session(new InputProfileHub(Compact(mode)));
        using var shell = new Shell(session);
        var menus = session.ActionService.Menus;
        menus.Library = UiResourceLibrary.FromDefinitions(new[]
        {
            new UiMenuDefinition { Name = StockUiConfigPages.Misc2Page,
                Frame = new UiMenuFrame { Width = 366, Height = 312 },
                Buttons = new List<UiMenuButton> { new() { ButtonId = 1, Width = 256, Height = 16 } } },
        });
        Assert.True(menus.Open(StockUiConfigPages.Misc2Page));
        var top = menus.Top;

        SpaceOpensChatThenEscapeClosesIt(session, shell.Window);
        Assert.Same(top, menus.Top);
    });

    [Theory]
    [InlineData(KeyboardMode.Compact1)]
    [InlineData(KeyboardMode.Compact2)]
    public Task CompactSpace_OpensChatWithATarget(KeyboardMode mode) => Run(() =>
    {
        // The issue's case: engaged, the target selected (#780).
        using var session = Session(new InputProfileHub(Compact(mode)));
        using var shell = new Shell(session);
        var target = new WorldEntity(0x01000101, 0x101, EntityType.Npc);
        session.ActionService.SetTarget(target);

        SpaceOpensChatThenEscapeClosesIt(session, shell.Window);
        Assert.Same(target, session.ActionService.CurrentTarget);
    });

    [Fact]
    public Task CompactSpace_OpensChatWithTheLogSelected() => Run(() =>
    {
        using var session = Session(new InputProfileHub(Compact(KeyboardMode.Compact1)));
        using var shell = new Shell(session);
        session.Chat.CycleLogWindow();
        Assert.True(session.Chat.IsLogSelected);

        SpaceOpensChatThenEscapeClosesIt(session, shell.Window);
        Assert.True(session.Chat.IsLogSelected);
        Assert.False(session.Chat.FullLogOpen);
    });

    [Fact]
    public Task CompactSpace_OpensChatOverTheFullLog() => Run(() =>
    {
        using var session = Session(new InputProfileHub(Compact(KeyboardMode.Compact1)));
        using var shell = new Shell(session);
        session.Chat.CycleLogWindow();
        session.Chat.OpenFullLog();
        Assert.True(session.Chat.FullLogOpen);

        SpaceOpensChatThenEscapeClosesIt(session, shell.Window);
        Assert.True(session.Chat.FullLogOpen);
    });

    [Fact]
    public Task Space_DoesNotOpenChatWhileAnEventMessageModeHidesTheLog() => Run(() =>
    {
        // In an event's message mode (0x67) the log, and the input line drawn on it, shows only while a line waits for
        // Confirm (#369): no chat key opens a line it could not show (#780), and Space opens it again once the mode ends.
        using var session = Session(new InputProfileHub(Compact(KeyboardMode.Compact1)));
        using var shell = new Shell(session);
        var window = shell.Window;
        var host = (IEventVmHost)session.Events;

        host.SetEventMessageMode(true, 80, 340);
        Assert.True(session.Events.HidesLog);
        Down(window, Key.Space, PhysicalKey.Space, " ");
        Text(window, " ");
        session.Locomotion.Update(Tick);
        Assert.False(session.Chat.Input.IsOpen);
        Up(window, Key.Space, PhysicalKey.Space);
        session.Locomotion.Update(Tick);
        // The slash key (OpenChat in every layout) reaches the game's input as well; it opens nothing either.
        Down(window, Key.OemQuestion, PhysicalKey.Slash, "/");
        Text(window, "/");
        session.Locomotion.Update(Tick);
        Assert.False(session.Chat.Input.IsOpen);
        Up(window, Key.OemQuestion, PhysicalKey.Slash);
        session.Locomotion.Update(Tick);

        host.SetEventMessageMode(false, 0, 0);
        Assert.False(session.Events.HidesLog);
        Down(window, Key.Space, PhysicalKey.Space, " ");
        Assert.True(session.Chat.Input.IsOpen);
        Up(window, Key.Space, PhysicalKey.Space);
    });

    [Fact]
    public Task CompactSpace_OpensChatOverTheSubTargetCursor() => Run(() =>
    {
        using var session = Session(new InputProfileHub(Compact(KeyboardMode.Compact1)));
        using var shell = new Shell(session);
        var npc = new WorldEntity(0x01000101, 0x101, EntityType.Npc);
        session.World.UpsertEntity(npc);
        session.ActionService.BeginSubTarget("Cure", Gordian.Engine.Actions.ActionTargetFlags.Npc,
            _ => Task.FromResult(Gordian.Engine.Actions.PlayerActionResult.Ok("Cure")), preferred: npc);
        var cursor = session.ActionService.SubTargeting;
        Assert.NotNull(cursor);

        SpaceOpensChatThenEscapeClosesIt(session, shell.Window);
        Assert.Same(cursor, session.ActionService.SubTargeting);
    });

    [Fact]
    public Task CompactSpace_OpensChatWhileAnEventRuns() => Run(() =>
    {
        // An NPC's event runs (here a long wait, 1C): Space opens the line and the event goes on under it.
        const uint Npc = 0x010F0061;
        byte[] script = EventDatBuilder.Build((Npc, new ushort[] { 155 }, new ushort[] { 0 }, new uint[] { 600 },
            new byte[] { 0x1C, 0x00, 0x80, 0x21 }));
        var previous = EventDialogController.DatLoader;
        EventDialogController.DatLoader = id => id == ZoneEventScript.GetFileId(0) ? script : null;
        try
        {
            using var session = Session(new InputProfileHub(Compact(KeyboardMode.Compact1)));
            using var shell = new Shell(session);
            session.World.UpsertEntity(new WorldEntity(Npc, (ushort)(Npc & 0x3FF), EntityType.Npc));
            session.NetworkManager.Progression.StartEvent(Npc, 0x60, 0, 155, 0);
            session.StepGame(Tick);
            Assert.True(session.Events.IsActive);

            SpaceOpensChatThenEscapeClosesIt(session, shell.Window);
            Assert.True(session.Events.IsActive);
        }
        finally
        {
            EventDialogController.DatLoader = previous;
        }
    });

    /// <summary>
    /// #1612, as retail (local LSB, 2026-12-23): menus under an open chat line ignore the mouse, so a clicked Key Assignment
    /// row takes neither the pointer nor the keyboard. With the line closed the same click waits.
    /// </summary>
    [Fact]
    public Task MenusUnderAnOpenChatLine_IgnoreTheMouse() => Run(() =>
    {
        using var session = Session(new InputProfileHub(Compact(KeyboardMode.Compact2)));
        using var shell = new Shell(session);
        var window = shell.Window;
        var menus = session.ActionService.Menus;
        OpenAssignment(menus);
        var list = menus.Top!;
        menus.SetScreenPlacements(new[] { new StockUiMenuPlacement(list, 0, 0, 1) });
        var cues = new List<StockUiSoundCue>();
        menus.SoundCue += cues.Add;

        session.Chat.Input.Open();
        Assert.True(menus.OnMouseMove(10, 24)); // the second row
        Assert.False(menus.IsOverEntry(10, 24));
        Assert.True(menus.OnMouseWheel(10, 24, -1));
        Assert.Equal(0, list.FirstRow);
        Click(Gordian.Engine.Input.MouseButton.Left);
        Click(Gordian.Engine.Input.MouseButton.Right);
        Assert.Same(list, menus.Top);
        Assert.Equal(1, list.SelectedButtonId);
        Assert.False(menus.IsCapturingKeyboard);
        Assert.Empty(cues);

        Assert.False(Down(window, Key.Q, PhysicalKey.Q, "q").Handled);
        Text(window, "q");
        Up(window, Key.Q, PhysicalKey.Q);
        Assert.Equal("q", session.Chat.Input.Text);
        PressEscape(session, window);
        Assert.False(session.Chat.Input.IsOpen);
        Assert.Same(list, menus.Top);

        Assert.True(menus.IsOverEntry(10, 24));
        menus.OnMouseWheel(10, 24, -1);
        Assert.Equal(1, list.FirstRow);
        Click(Gordian.Engine.Input.MouseButton.Left);
        Assert.Equal(2, list.SelectedButtonId);
        Assert.True(menus.IsCapturingKeyboard);

        void Click(Gordian.Engine.Input.MouseButton button)
        {
            Assert.True(menus.OnMouseDown(button, 10, 24));
            Assert.True(menus.OnMouseUp(button, 10, 24));
        }
    });

    /// <summary>#1612: no chat key opens the line over Key Assignment, and Space starts no wait (retail, local LSB, 2026-12-23).</summary>
    [Theory]
    [InlineData(KeyboardMode.Compact2, Key.Space, PhysicalKey.Space, " ", KeyModifiers.None)]
    [InlineData(KeyboardMode.Full, Key.Space, PhysicalKey.Space, " ", KeyModifiers.None)]
    [InlineData(KeyboardMode.Compact2, Key.OemQuestion, PhysicalKey.Slash, "/", KeyModifiers.None)]
    [InlineData(KeyboardMode.Full, Key.OemQuestion, PhysicalKey.Slash, "/", KeyModifiers.None)]
    [InlineData(KeyboardMode.Full, Key.S, PhysicalKey.S, "s", KeyModifiers.Control)]
    public Task ChatKeysOverKeyAssignment_OpenNoLine(KeyboardMode mode, Key key, PhysicalKey physical, string text, KeyModifiers modifiers) => Run(() =>
    {
        using var session = Session(new InputProfileHub(Compact(mode)));
        using var shell = new Shell(session);
        var menus = session.ActionService.Menus;
        OpenAssignment(menus);
        var list = menus.Top!;

        Down(shell.Window, key, physical, text, modifiers);
        Text(shell.Window, text);
        session.Locomotion.Update(Tick);
        Up(shell.Window, key, physical);
        session.Locomotion.Update(Tick);
        Assert.False(session.Chat.Input.IsOpen);
        Assert.False(menus.IsCapturingKeyboard);
        Assert.Same(list, menus.Top);

        menus.CloseAll();
        Down(shell.Window, key, physical, text, modifiers);
        Assert.True(session.Chat.Input.IsOpen); // the same key opens it from play
    });

    /// <summary>#1612: a chat line an event opens over a waiting row gets the keys; Escape closes it, then ends the wait.</summary>
    [Fact]
    public Task ChatOpenedOverAWaitingRow_HasTheKeyboardUntilItCloses() => Run(() =>
    {
        using var session = Session(new InputProfileHub(Compact(KeyboardMode.Compact2)));
        using var shell = new Shell(session);
        var window = shell.Window;
        var menus = session.ActionService.Menus;
        OpenCapture(menus);
        var list = menus.Top!;
        session.Chat.Input.OpenNumber(3, _ => { });

        Assert.False(Down(window, Key.D4, PhysicalKey.Digit4, "4").Handled);
        Text(window, "4");
        Up(window, Key.D4, PhysicalKey.Digit4);
        session.Locomotion.Update(Tick);
        Assert.Equal("4", session.Chat.Input.Text);
        Assert.True(menus.IsCapturingKeyboard);

        PressEscape(session, window);
        Assert.False(session.Chat.Input.IsOpen);
        Assert.True(menus.IsCapturingKeyboard);
        PressEscape(session, window);
        Assert.False(menus.IsCapturingKeyboard);
        Assert.Same(list, menus.Top);
    });

    private static void PressEscape(CharacterSession session, ViewportWindow window)
    {
        Down(window, Key.Escape, PhysicalKey.Escape, "\u001b");
        session.Locomotion.Update(Tick);
        Up(window, Key.Escape, PhysicalKey.Escape);
        session.Locomotion.Update(Tick);
    }

    private static InputProfile Compact(KeyboardMode mode)
    {
        var profile = InputProfile.CreateDefault();
        profile.KeyboardLayout!.Mode = mode;
        return profile;
    }

    /// <summary>Space opens the line, untyped and without Confirm; Escape then closes only the line.</summary>
    private static void SpaceOpensChatThenEscapeClosesIt(CharacterSession session, ViewportWindow window)
    {
        var press = Down(window, Key.Space, PhysicalKey.Space, " ");
        Assert.True(press.Handled);
        Text(window, " "); // the opening Space is not typed
        Pump(session);
        Assert.True(session.Chat.Input.IsOpen);
        Assert.Equal(string.Empty, session.Chat.Input.Text);
        Assert.False(session.InputState.IsKeyHeld(GordianKey.Space));
        Assert.False(session.InputState.IsActionHeld(InputAction.Confirm));
        Up(window, Key.Space, PhysicalKey.Space);

        Down(window, Key.Escape, PhysicalKey.Escape, "\u001b");
        Pump(session);
        Assert.False(session.Chat.Input.IsOpen);
    }

    /// <summary>#1472: the deletion's Delete button answers only while D is down; letting it go takes that back.</summary>
    [Fact]
    public Task LobbyDeletion_WantsTheDKeyHeld() => Run(() =>
    {
        var lobby = DeletingLobby();
        using var shell = new Shell(lobby);
        var window = shell.Window;
        var erase = lobby.Prompt;
        void Return() => Down(window, Key.Enter, PhysicalKey.Enter, "\r");

        Return();
        Assert.Same(erase, lobby.Prompt);
        Down(window, Key.D, PhysicalKey.D, "d");
        Up(window, Key.D, PhysicalKey.D);
        Return();
        Assert.Same(erase, lobby.Prompt);

        Down(window, Key.D, PhysicalKey.D, "d");
        Return();
        Assert.NotSame(erase, lobby.Prompt);
        Assert.Contains(lobby.Prompt!.Lines, line => line.Contains("30"));
    });

    /// <summary>A lobby on the deletion's second question, the cursor on Delete; its countdown never gets past the first second.</summary>
    private static LobbyController DeletingLobby()
    {
        var backend = new LobbyRenderTests.FakeBackend();
        backend.List.Add(LobbyRenderTests.Character(1, "Knot", 1, 0, 1, 1));
        var lobby = new LobbyController(backend, null, null, showLicence: false)
        {
            DeleteCountdownTick = () => new TaskCompletionSource().Task,
        };
        lobby.Activate(lobby.ActiveMenu!, LobbyController.DeleteButton);
        lobby.HandleInput(LobbyInput.Confirm); // the character
        lobby.Activate(lobby.ActiveMenu!, LobbyController.PromptFirstButton); // Yes
        lobby.HandleInput(LobbyInput.Left); // Delete
        return lobby;
    }

    private static CharacterSession Session(InputProfileHub hub) => new(
        "Routing_" + Guid.NewGuid().ToString("N"), 1, "fixture",
        new SessionNetworkManager("127.0.0.1", 54230), hub);

    private static async Task Run(Action test)
    {
        await using var app = HeadlessUnitTestSession.StartNew(typeof(Application));
        await app.Dispatch(test, TestContext.Current.CancellationToken);
    }

    private sealed class Shell : IDisposable
    {
        public ViewportWindow Window { get; }
        public Shell(CharacterSession session) : this(vm => vm.ActiveTab = vm.AddSession(session)) { }
        public Shell(LobbyController lobby) : this(vm => vm.AddLobby(lobby)) { }
        private Shell(Action<ViewportViewModel> fill)
        {
            var vm = new ViewportViewModel();
            fill(vm);
            Window = new ViewportWindow("KeyboardRouting_" + Guid.NewGuid().ToString("N"));
            Window.FindControl<Gordian.App.Graphics.VeldridViewportControl>("ViewportControl")!.IsVisible = false;
            Window.DataContext = vm;
        }
        public void Dispose() => Window.Close();
    }

    private static KeyEventArgs Down(ViewportWindow window, Key key, PhysicalKey physical, string symbol,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        var e = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent,
            Key = key, PhysicalKey = physical, KeySymbol = symbol, KeyModifiers = modifiers };
        window.RaiseEvent(e);
        return e;
    }

    private static void Up(ViewportWindow window, Key key, PhysicalKey physical) =>
        window.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key, PhysicalKey = physical });

    private static void Text(ViewportWindow window, string text) =>
        window.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text });

    private static void Pump(CharacterSession session)
    {
        session.InputState.SuppressKeyboardActions = session.ActionService.Menus.IsCapturingKeyboard;
        session.InputState.Update(session.Locomotion.Profile, Tick);
        session.ActionService.Menus.ProcessInput(session.InputState, Tick);
    }

    private static void OpenCapture(StockUiMenuController menus)
    {
        OpenAssignment(menus);
        menus.Activate();
        Assert.True(menus.IsCapturingKeyboard);
        Assert.Equal(StockUiMenuController.KeyCapturePrompt, menus.Top!.Rows[0].Text);
    }

    /// <summary>Opens Key Assignment's Movement window with the pointer on its first row, Move Up.</summary>
    private static void OpenAssignment(StockUiMenuController menus)
    {
        UiMenuButton Button(int id) => new() { ButtonId = (short)id, Y = (short)(16 * (id - 1)), Width = 256, Height = 16 };
        menus.Library = UiResourceLibrary.FromDefinitions(new[]
        {
            new UiMenuDefinition { Name = StockUiConfigPages.Misc2Page,
                Frame = new UiMenuFrame { Width = 366, Height = 312 },
                Buttons = new List<UiMenuButton> { Button(StockUiMenuController.KeyAssignMovementButton) } },
            new UiMenuDefinition { Name = StockUiMenuController.KeyAssignMovementMenu,
                Frame = new UiMenuFrame { Width = 366, Height = 248 },
                Buttons = Enumerable.Range(1, 14).Select(Button).ToList() },
        });
        Assert.True(menus.Open(StockUiConfigPages.Misc2Page));
        menus.Top!.SelectedButtonId = StockUiMenuController.KeyAssignMovementButton;
        menus.Activate();
        menus.Top!.SelectedButtonId = 1;
    }
}
