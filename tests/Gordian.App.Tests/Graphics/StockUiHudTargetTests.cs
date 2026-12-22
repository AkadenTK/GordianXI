// tests/Gordian.App.Tests/Graphics/StockUiHudTargetTests.cs
using Gordian.App.Graphics;
using Gordian.Core.Network;
using Gordian.Core.Resources.Ui;
using Gordian.Engine.Sessions;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>When the target window and the target arrows are off the screen.</summary>
    public class StockUiHudTargetTests
    {
        [Theory]
        [InlineData(StockUiTrade.NpcMenu, true)]
        [InlineData(StockUiTrade.Menu, false)]
        public void HidesTarget_WhileATradeWindowIsOpen(string menuName, bool npc)
        {
            // Retail on local LSB, 2026-12-21 (#1488): hidden beside the hand-over window and a player trade, back after.
            using var session = new CharacterSession("Tester", 1, "acct", new SessionNetworkManager("127.0.0.1", 54231));
            var menus = session.ActionService.Menus;
            menus.Library = UiResourceLibrary.FromDefinitions(new[]
            {
                new UiMenuDefinition { Name = menuName, Buttons = new[] { new UiMenuButton { ButtonId = 1 } } },
            });
            Assert.False(StockUiHud.HidesTarget(session));

            if (npc) menus.OpenNpcTrade(null, new StockUiTradeTarget(0x010EB02C, 44, "Michea", StockUiTradeTargetKind.Npc));
            else menus.OnTradeResult(Gordian.Core.Network.Packets.TradeResultKind.Start, 9, 1024);
            Assert.True(StockUiHud.HidesTarget(session));

            menus.CloseTrade();
            Assert.False(StockUiHud.HidesTarget(session));
        }
    }
}
