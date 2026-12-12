// tests/Gordian.App.Tests/Graphics/StockUiHudQuietTests.cs
using System;
using System.Collections.Generic;
using Gordian.App.Graphics;
using Gordian.Core.Network;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Sessions;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>
    /// What the HUD keeps up once nothing asks for it: the empty help bar after a menu closes (#1127) and the log under an event
    /// question (#1125).
    /// </summary>
    public class StockUiHudQuietTests
    {
        [Theory]
        [InlineData(double.NaN, false)] // no help bar since login: retail draws none
        [InlineData(0.0, true)]
        [InlineData(3.15, true)]
        [InlineData(StockUiHelpBar.LingerSeconds, false)]
        [InlineData(60.0, false)]
        public void HelpBar_LingersEmptyForRetailsHoldAfterTheLastBar(double secondsSince, bool lingers) =>
            Assert.Equal(lingers, StockUiHelpBar.Lingers(secondsSince));

        [Fact]
        public void EventQuestion_KeepsWindow1AtItsFullSize()
        {
            var session = new CharacterSession($"Quiet{Guid.NewGuid():N}"[..15], 1, "acct", new SessionNetworkManager("127.0.0.1", 54231));
            var hud = new StockUiHud();
            var menus = session.ActionService.Menus;
            menus.Library = UiResourceLibrary.FromDefinitions(new[]
            {
                new UiMenuDefinition
                {
                    Name = StockUiMenuController.QueryMenu,
                    Frame = new UiMenuFrame { X = 16, Y = 208, Width = 366, Height = 88, Anchor = UiAnchor.BottomLeft },
                    Buttons = new List<UiMenuButton> { new() { ButtonId = 1, X = 28, Y = 28, Width = 132, Height = 16 } },
                },
            });

            // A reactive log (retail's default, minimum 0) with nothing new stays shut.
            hud.TickHiddenLog(session);
            Assert.Equal(0, hud.LogSizing(session, 1).Lines);

            // The Seekers of Adoulin prompt: the whole log comes up under it and stays while it waits.
            var query = menus.OpenQuery(new[] { "Start Seekers of Adoulin?" },
                new[] { new StockUiQueryOption(1, "Yes (View cutscene)."), new StockUiQueryOption(2, "Maybe later.") }, 1, _ => { });
            Assert.NotNull(query);
            hud.TickHiddenLog(session);
            int full = session.ActionService.UiSettings.GetValue(StockUiSettingKey.Window1MaxLines);
            Assert.Equal(full, hud.LogSizing(session, 1).Lines);
        }
    }
}
