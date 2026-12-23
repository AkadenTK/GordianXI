using System;
using System.Linq;
using Gordian.Engine.Input;
using Xunit;

namespace Gordian.Engine.Tests.Input;

public class KeyboardLayoutTests
{
    [Fact]
    public void LegacyLoad_DoesNotInventMissingOrExplicitlyUnboundKeyboardKeys()
    {
        var saved = new InputProfile("Compact custom", "preserved");
        saved.Bind(InputAction.MoveForward, new InputChord(GordianKey.B));
        saved.Bindings[InputAction.ToggleLockOn] = new();
        var loaded = InputProfile.FromJson(saved.SaveToJson());
        Assert.Empty(loaded.GetChords(InputAction.ToggleLockOn));
        Assert.Equal(new[] { new InputChord(GordianKey.B) }, loaded.Bindings.Values.SelectMany(c => c).Where(Keyboard));
    }

    [Fact]
    public void LayeredSession_FullSelectionImmediatelyResolvesKeypadAndKeepsSharedMap()
    {
        var profile = InputProfile.FromJson("""{"keyboardLayout":{"revision":1,"mode":2,"overrides":{}},"bindings":{}}""");
        var hub = new InputProfileHub(profile);
        using var session = new Gordian.Engine.Sessions.CharacterSession("Preset_" + Guid.NewGuid().ToString("N"), 1001, "fixture",
            new Gordian.Core.Network.SessionNetworkManager("127.0.0.1", 54230), hub);
        Assert.True(session.Locomotion.Profile.TryGetAction(new InputChord(GordianKey.W), out var action));
        Assert.Equal(InputAction.MoveForward, action);
        Assert.Empty(hub.Profile.GetChords(InputAction.MoveForward));
        session.ActionService.Menus.SetSetting(Gordian.Engine.Ui.StockUiSettingKey.KeyboardSize, 0);
        Assert.True(session.Locomotion.Profile.TryGetAction(new InputChord(GordianKey.NumPad8), out action));
        Assert.Equal(InputAction.MoveForward, action);
    }

    [Theory]
    [InlineData(KeyboardMode.Full)]
    [InlineData(KeyboardMode.Compact1)]
    [InlineData(KeyboardMode.Compact2)]
    public void Overrides_ReplaceUnbindAndSuppressOnlySameContext(KeyboardMode mode)
    {
        var profile = InputProfile.FromJson("""{"keyboardLayout":{"revision":1,"mode":0,"overrides":{"MoveForward":["Up"],"ToggleCameraMode":[],"FutureAction":["FutureKey"],"Heal":["FutureChord"]}},"bindings":{}}""");
        var effective = KeyboardLayout.Resolve(profile, mode);
        Assert.Equal(new[] { new InputChord(GordianKey.Up) }, effective.GetChords(InputAction.MoveForward));
        Assert.Empty(effective.GetChords(InputAction.ToggleCameraMode));
        Assert.Empty(effective.GetChords(InputAction.Heal));
        Assert.True(effective.TryGetAction(new InputChord(GordianKey.Up), false, out var game));
        Assert.Equal(InputAction.MoveForward, game);
        Assert.True(effective.TryGetAction(new InputChord(GordianKey.Up), true, out var menu));
        Assert.Equal(InputAction.MenuUp, menu);
        Assert.Contains("FutureKey", InputProfile.FromJson(profile.SaveToJson()).Clone().SaveToJson());
    }

    [Fact]
    public void Assignment_RecordsBothSidesOfSwapAsOverrides_AndResetRestoresInheritedKeys()
    {
        var shared = InputProfile.FromJson("""{"keyboardLayout":{"revision":1,"mode":2,"overrides":{"FutureAction":["FutureKey"]}},"bindings":{}}""");
        var effective = KeyboardLayout.Resolve(shared, KeyboardMode.Compact2);
        KeyboardAssignments.Assign(effective, KeyboardAssignments.Movement[0], new InputChord(GordianKey.S));
        // Keypad 8 is a fixed key in the compact sizes (#1039): it stays on Move Up beside the assigned key.
        Assert.Equal(new[] { "NumPad8", "S" }, effective.KeyboardLayout!.Overrides["MoveForward"]);
        Assert.Equal(new[] { "NumPad2", "W" }, effective.KeyboardLayout.Overrides["MoveBackward"]);
        KeyboardAssignments.ResetDefaults(effective);
        Assert.False(effective.KeyboardLayout.Overrides.ContainsKey("MoveForward"));
        Assert.Contains("FutureAction", effective.KeyboardLayout.Overrides.Keys);
        Assert.Contains(new InputChord(GordianKey.W), KeyboardLayout.Resolve(effective, KeyboardMode.Compact2).GetChords(InputAction.MoveForward));
    }

    [Fact]
    public void ModeChange_DoesNotTriggerAnAlreadyHeldKeyUnderTheNewMap()
    {
        var hub = new InputProfileHub(InputProfile.CreateDefault());
        using var session = new Gordian.Engine.Sessions.CharacterSession("Held_" + Guid.NewGuid().ToString("N"), 1001, "fixture",
            new Gordian.Core.Network.SessionNetworkManager("127.0.0.1", 54230), hub);
        session.ActionService.Menus.SetSetting(Gordian.Engine.Ui.StockUiSettingKey.KeyboardSize, 2);
        session.InputState.SetKeyDown(GordianKey.NumPad7);
        session.InputState.Update(session.Locomotion.Profile, TimeSpan.FromMilliseconds(16));
        session.ActionService.Menus.SetSetting(Gordian.Engine.Ui.StockUiSettingKey.KeyboardSize, 0);
        session.InputState.Update(session.Locomotion.Profile, TimeSpan.FromMilliseconds(16));
        Assert.False(session.InputState.WasActionTriggered(InputAction.ToggleAutorun));
        Assert.False(session.InputState.IsActionHeld(InputAction.ToggleAutorun));
        session.InputState.SetKeyDown(GordianKey.NumPad7); // native repeat must remain blocked
        session.InputState.Update(session.Locomotion.Profile, TimeSpan.FromMilliseconds(16));
        Assert.False(session.InputState.IsActionHeld(InputAction.ToggleAutorun));
        session.InputState.SetKeyUp(GordianKey.NumPad7);
        session.InputState.SetKeyDown(GordianKey.NumPad7);
        session.InputState.Update(session.Locomotion.Profile, TimeSpan.FromMilliseconds(16));
        Assert.True(session.InputState.WasActionTriggered(InputAction.ToggleAutorun));
    }

    [Fact]
    public void FullTyping_DoesNotStealExplicitGameplayOverride()
    {
        var shared = InputProfile.CreateDefault();
        shared.KeyboardLayout!.Mode = KeyboardMode.Full;
        shared.KeyboardLayout.Overrides["MoveForward"] = new() { "B" };
        var chat = new Gordian.Engine.Ui.StockUiChat { Settings = () => new Gordian.Engine.Ui.StockUiSettings() };
        Assert.False(chat.TryOpenForTyping(GordianKey.B, InputModifiers.None, KeyboardLayout.Resolve(shared, KeyboardMode.Full)));
        Assert.True(chat.TryOpenForTyping(GordianKey.C, InputModifiers.None, KeyboardLayout.Resolve(shared, KeyboardMode.Full)));
    }

    [Fact]
    public void UnknownEmptyAndFutureChords_SurviveAutomaticMigrationRestoreReload()
    {
        var p = InputProfile.FromJson("""{"futureSetting":{"x":7},"bindings":{"FutureEmpty":[],"FutureAction":["FutureKey"],"MoveForward":["FutureMove"]}}""");
        Assert.Contains("FutureEmpty", p.SaveToJson());
        Assert.NotNull(p.KeyboardLayout);
        KeyboardAssignments.ResetDefaults(p);
        var loaded = InputProfile.FromJson(p.SaveToJson()).Clone();
        Assert.Contains("futureSetting", loaded.SaveToJson());
        Assert.Contains("FutureEmpty", loaded.SaveToJson());
        Assert.Contains("FutureMove", loaded.KeyboardLayout!.Overrides["MoveForward"]);
        Assert.Empty(KeyboardLayout.Resolve(loaded, KeyboardMode.Full).GetChords(InputAction.MoveForward));
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public void EveryMode_ReloadsSharedLayout_PreservesOtherCharacterDraft(int mode)
    {
        var hub = new InputProfileHub(InputProfile.CreateDefault());
        string name = "ReloadPreset_" + Guid.NewGuid().ToString("N");
        using var a = new Gordian.Engine.Sessions.CharacterSession(name, 1001, "fixture", new Gordian.Core.Network.SessionNetworkManager("127.0.0.1", 54230), hub);
        using var b = new Gordian.Engine.Sessions.CharacterSession(name + "B", 1002, "fixture", new Gordian.Core.Network.SessionNetworkManager("127.0.0.1", 54230), hub);
        a.Chat.Input.Open(); a.Chat.Input.InsertText("unsent draft");
        a.ActionService.Menus.SetSetting(Gordian.Engine.Ui.StockUiSettingKey.KeyboardSize, mode);
        hub.SetProfile(InputProfile.FromJson(hub.Profile.SaveToJson()));
        Assert.Equal("unsent draft", a.Chat.Input.Text);
        Assert.Contains(new InputChord(mode == 0 ? GordianKey.NumPad8 : GordianKey.W), a.Locomotion.Profile.GetChords(InputAction.MoveForward));
        Assert.Contains(new InputChord(mode == 0 ? GordianKey.NumPad8 : GordianKey.W), b.Locomotion.Profile.GetChords(InputAction.MoveForward));
        Assert.Equal(mode, (int)InputProfile.FromJson(hub.Profile.SaveToJson()).KeyboardLayout!.Mode);
        Assert.Empty(hub.Profile.GetChords(InputAction.MoveForward));
    }

    /// <summary>
    /// Retail types the channel's command and keeps the default chat mode; the line's tab follows the command (local LSB,
    /// 2026-12-20, #1484).
    /// </summary>
    [Theory]
    [InlineData(GordianKey.S, "/say ", Gordian.Engine.Ui.ChatInputMode.Say)]
    [InlineData(GordianKey.P, "/party ", Gordian.Engine.Ui.ChatInputMode.Party)]
    [InlineData(GordianKey.L, "/linkshell ", Gordian.Engine.Ui.ChatInputMode.Linkshell)]
    [InlineData(GordianKey.T, "/tell ", Gordian.Engine.Ui.ChatInputMode.Tell)]
    [InlineData(GordianKey.U, "/unity ", Gordian.Engine.Ui.ChatInputMode.Unity)]
    [InlineData(GordianKey.X, "/linkshell2 ", Gordian.Engine.Ui.ChatInputMode.Linkshell2)]
    [InlineData(GordianKey.Q, "/assiste ", Gordian.Engine.Ui.ChatInputMode.AssistE)]
    public void ChatShortcuts_TypeTheChannelsCommand(GordianKey key, string text, Gordian.Engine.Ui.ChatInputMode tab)
    {
        foreach (var mode in Enum.GetValues<KeyboardMode>())
        foreach (var modifier in new[] { InputModifiers.Control, InputModifiers.Alt })
        {
            var chat = new Gordian.Engine.Ui.StockUiChat();
            chat.Input.SetMode(Gordian.Engine.Ui.ChatInputMode.Shout);
            Assert.True(chat.TryOpen(key, modifier, KeyboardLayout.Resolve(InputProfile.CreateDefault(), mode)));
            Assert.True(chat.Input.IsOpen);
            Assert.Equal(text, chat.Input.Text);
            Assert.Equal(tab, chat.Input.TabMode);
            Assert.Equal(Gordian.Engine.Ui.ChatInputMode.Shout, chat.Input.Mode);
        }
    }

    [Fact]
    public void ExplicitUnboundChat_DoesNotReappearThroughImplicitSpaceOpening()
    {
        var p = InputProfile.CreateDefault();
        p.KeyboardLayout!.Overrides["OpenChat"] = new();
        var chat = new Gordian.Engine.Ui.StockUiChat();
        Assert.False(chat.TryOpen(GordianKey.Space, InputModifiers.None, KeyboardLayout.Resolve(p, KeyboardMode.Full)));
        Assert.False(chat.TryOpen(GordianKey.Enter, InputModifiers.None, KeyboardLayout.Resolve(p, KeyboardMode.Full)));
    }

    [Theory]
    [InlineData(KeyboardMode.Full)]
    [InlineData(KeyboardMode.Compact1)]
    [InlineData(KeyboardMode.Compact2)]
    public void FreshProfile_EnterAndKeypadEnterAreConfirm_SpaceOpensChat(KeyboardMode mode)
    {
        var shared = InputProfile.FromJson("""{"keyboardLayout":{"revision":1,"mode":0,"overrides":{}},"bindings":{}}""");
        var profile = KeyboardLayout.Resolve(shared, mode);
        foreach (var key in new[] { GordianKey.Enter, GordianKey.NumPadEnter })
        {
            Assert.True(profile.TryGetAction(new InputChord(key), out var action));
            Assert.Equal(InputAction.Confirm, action);
            var chat = new Gordian.Engine.Ui.StockUiChat();
            Assert.False(chat.TryOpen(key, InputModifiers.None, profile));
            Assert.False(chat.Input.IsOpen);
        }
        var spaceChat = new Gordian.Engine.Ui.StockUiChat();
        Assert.True(spaceChat.TryOpen(GordianKey.Space, InputModifiers.None, profile, " "));
        Assert.Empty(spaceChat.Input.Text);
    }

    [Theory]
    [InlineData(false, KeyboardMode.Full)]
    [InlineData(true, KeyboardMode.Compact1)]
    [InlineData(true, KeyboardMode.Compact2)]
    public void MigratedLegacyProfile_EnterStaysConfirmAndNeverOpensChat(bool compact, KeyboardMode mode)
    {
        var legacy = compact ? InputProfile.CreateCompact() : InputProfile.CreateFullNumpad();
        var migrated = InputProfile.FromJson(legacy.SaveToJson());
        var profile = KeyboardLayout.Resolve(migrated, mode);
        Assert.True(profile.TryGetAction(new InputChord(GordianKey.Enter), out var action));
        Assert.Equal(InputAction.Confirm, action);
        var chat = new Gordian.Engine.Ui.StockUiChat();
        Assert.False(chat.TryOpen(GordianKey.Enter, InputModifiers.None, profile));
        Assert.False(chat.TryOpen(GordianKey.NumPadEnter, InputModifiers.None, profile));
        Assert.False(chat.Input.IsOpen);
        // The legacy chat key still opens the line.
        Assert.True(chat.TryOpen(GordianKey.OemSlash, InputModifiers.None, profile, "/"));
    }

    /// <summary>A Commands key changed at one Keyboard Size leaves every size its own plain key (#1484).</summary>
    [Theory]
    [InlineData(KeyboardMode.Full)]
    [InlineData(KeyboardMode.Compact1)]
    [InlineData(KeyboardMode.Compact2)]
    public void CommandsKey_ChangedAtOneSize_LeavesThePlainKeysOfEverySize(KeyboardMode assignedAt)
    {
        var p = InputProfile.CreateDefault();
        p.KeyboardLayout!.Mode = assignedAt;
        KeyboardAssignments.Assign(p, KeyboardAssignments.Commands.Single(f => f.Label == "Heal"), new InputChord(GordianKey.K));
        p = InputProfile.FromJson(p.SaveToJson());

        foreach (var mode in Enum.GetValues<KeyboardMode>())
        {
            var resolved = KeyboardLayout.Resolve(p, mode);
            var plain = KeyboardLayout.Catalog(mode).GetChords(InputAction.Heal).Where(c => c.Modifiers == InputModifiers.None);
            Assert.Equal(plain, resolved.GetChords(InputAction.Heal).Where(c => c.Modifiers == InputModifiers.None));
            foreach (var modifier in new[] { InputModifiers.Control, InputModifiers.Alt })
            {
                Assert.True(resolved.TryGetAction(new InputChord(GordianKey.K, modifier), out var action));
                Assert.Equal(InputAction.Heal, action);
                Assert.DoesNotContain(new InputChord(GordianKey.H, modifier), resolved.GetChords(InputAction.Heal));
            }
        }

        p.KeyboardLayout!.Mode = KeyboardMode.Full;
        Assert.True(new Gordian.Engine.Ui.StockUiChat().TryOpenForTyping(GordianKey.H, InputModifiers.None, KeyboardLayout.Resolve(p, KeyboardMode.Full)));

        KeyboardAssignments.ResetDefaults(p);
        Assert.Empty(p.KeyboardLayout.CtrlAltOverrides);
        Assert.Contains(new InputChord(GordianKey.H, InputModifiers.Control), KeyboardLayout.Resolve(p, KeyboardMode.Full).GetChords(InputAction.Heal));
    }

    /// <summary>A Movement key changed after the Commands key saves the whole action once, with both keys.</summary>
    [Fact]
    public void MovementKey_ChangedAfterTheCommandsKey_KeepsBoth()
    {
        var p = InputProfile.CreateDefault();
        p.KeyboardLayout!.Mode = KeyboardMode.Compact2;
        KeyboardAssignments.Assign(p, KeyboardAssignments.Commands.Single(f => f.Label == "Heal"), new InputChord(GordianKey.K));
        KeyboardAssignments.Assign(p, KeyboardAssignments.Movement.Single(f => f.Label == "Heal"), new InputChord(GordianKey.G));
        Assert.False(p.KeyboardLayout.CtrlAltOverrides.ContainsKey(nameof(InputAction.Heal)));
        Assert.Equal(new[] { "Alt+K", "Ctrl+K", "G" }, KeyboardLayout.Resolve(p, KeyboardMode.Compact2).GetChords(InputAction.Heal)
            .Where(Keyboard).Select(KeyboardAssignments.KeyName).Order(StringComparer.Ordinal));
    }

    /// <summary>A chat action's plain key from an earlier build goes when its row or that key is assigned again (#1484).</summary>
    [Theory]
    [InlineData("Chat: /Say", GordianKey.G)]
    [InlineData("Hide/Show Window", GordianKey.K)]
    public void PlainChatKeyOfAnEarlierBuild_IsLetGo(string label, GordianKey key)
    {
        var p = InputProfile.CreateDefault();
        p.KeyboardLayout!.Overrides[nameof(InputAction.OpenSayChat)] = new() { "K" };
        KeyboardAssignments.Assign(p, KeyboardAssignments.All.First(f => f.Label == label), new InputChord(key));
        Assert.DoesNotContain(new InputChord(GordianKey.K), KeyboardLayout.Resolve(p, p.KeyboardLayout.Mode).GetChords(InputAction.OpenSayChat));
    }

    /// <summary>A row that takes Ctrl with a Commands key empties that row instead of leaving it half a key.</summary>
    [Fact]
    public void CtrlKeyGivenToAnotherRow_EmptiesTheCommandsRow()
    {
        var p = InputProfile.CreateDefault();
        var items = KeyboardAssignments.Commands.Single(f => f.Label == "Items");
        var reset = KeyboardAssignments.Commands.Single(f => f.Label == "Reset Camera");
        KeyboardAssignments.Assign(p, reset, new InputChord(GordianKey.I, InputModifiers.Control));
        var resolved = KeyboardLayout.Resolve(p, p.KeyboardLayout!.Mode);
        Assert.Equal("Ctrl+I", KeyboardAssignments.Describe(resolved, reset));
        Assert.Equal(string.Empty, KeyboardAssignments.Describe(resolved, items));

        // The other way round, the row gets the Commands row's previous key as it had its own: with Ctrl alone.
        var magic = KeyboardAssignments.Commands.Single(f => f.Label == "Magic");
        KeyboardAssignments.Assign(p, magic, new InputChord(GordianKey.I));
        resolved = KeyboardLayout.Resolve(p, p.KeyboardLayout.Mode);
        Assert.Equal("I", KeyboardAssignments.Describe(resolved, magic));
        Assert.Equal("Ctrl+M", KeyboardAssignments.Describe(resolved, reset));
    }

    /// <summary>
    /// Retail's compact sizes (local LSB, 2026-12-21, #1543): I / K / J / L move the menu pointer while a menu is open and
    /// turn the camera otherwise; Compact 1 differs from Compact 2 only in having no Q / E camera turn.
    /// </summary>
    [Theory]
    [InlineData(KeyboardMode.Compact1)]
    [InlineData(KeyboardMode.Compact2)]
    public void CompactSizes_ShareRetailsKeys_ExceptQAndE(KeyboardMode mode)
    {
        var p = KeyboardLayout.Resolve(InputProfile.CreateDefault(), mode);
        foreach (var (key, menu, camera) in new[]
        {
            (GordianKey.I, InputAction.MenuUp, InputAction.CameraPitchUp), (GordianKey.K, InputAction.MenuDown, InputAction.CameraPitchDown),
            (GordianKey.J, InputAction.MenuLeft, InputAction.CameraYawLeft), (GordianKey.L, InputAction.MenuRight, InputAction.CameraYawRight),
            (GordianKey.Up, InputAction.MenuUp, InputAction.CameraPitchUp), (GordianKey.Left, InputAction.MenuLeft, InputAction.CameraYawLeft),
        })
        {
            Assert.Equal((key, menu), (key, Action(key, true)));
            Assert.Equal((key, camera), (key, Action(key, false)));
        }
        foreach (var (key, action) in new[]
        {
            (GordianKey.R, InputAction.ToggleAutorun), (GordianKey.Z, InputAction.ToggleWalkRun), (GordianKey.H, InputAction.Heal),
            (GordianKey.OemPeriod, InputAction.CameraZoomIn), (GordianKey.OemComma, InputAction.CameraZoomOut), (GordianKey.PageUp, InputAction.CameraZoomIn),
            (GordianKey.OemCloseBracket, InputAction.ToggleWindows), (GordianKey.OemOpenBracket, InputAction.Screenshot),
        })
            Assert.Equal((key, action), (key, Action(key, false)));
        Assert.Equal(mode == KeyboardMode.Compact2, p.TryGetAction(new InputChord(GordianKey.Q), false, out _));
        Assert.Equal(mode == KeyboardMode.Compact2, p.TryGetAction(new InputChord(GordianKey.E), false, out _));

        InputAction? Action(GordianKey key, bool menuOpen) => p.TryGetAction(new InputChord(key), menuOpen, out var action) ? action : null;
    }

    [Fact]
    public void KeyboardResolution_DoesNotReorderExistingControllerCollisions()
    {
        var p = new InputProfile { KeyboardLayout = new KeyboardLayout() };
        p.Bind(InputAction.ToggleAutorun, new InputChord(GamepadButton.A));
        p.Bind(InputAction.MoveForward, new InputChord(GamepadButton.A));
        Assert.True(KeyboardLayout.Resolve(p, KeyboardMode.Full).TryGetAction(new InputChord(GamepadButton.A), out var action));
        Assert.Equal(InputAction.ToggleAutorun, action);
    }

    private static bool Keyboard(InputChord c) => c.Key != GordianKey.None && !c.IsMouseChord && !c.IsGamepadChord;
}
