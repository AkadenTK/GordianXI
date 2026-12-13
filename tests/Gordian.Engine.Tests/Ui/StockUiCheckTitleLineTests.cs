// tests/Gordian.Engine.Tests/Ui/StockUiCheckTitleLineTests.cs
using System;
using System.Collections.Generic;
using Gordian.Core.Network;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Models;
using Gordian.Core.Resources.Tables;
using Gordian.Core.World;
using Gordian.Engine.Input;
using Gordian.Engine.Sessions;
using Gordian.Engine.Tests.Input;
using Gordian.Engine.Ui;
using Gordian.Tests.Shared;
using Xunit;

namespace Gordian.Engine.Tests.Ui
{
    /// <summary>The "'s title:" line a check of another player prints (#1177; retail on local LSB, 2026-12-12).</summary>
    public class StockUiCheckTitleLineTests
    {
        private static InspectMessageInfo Inspect(bool self, uint title = 206) => new("Bevel", string.Empty, true, self, 1, title);

        private static string? Titles(int id) => id == 206 ? "New Adventurer" : null;

        [Fact]
        public void AnotherPlayer_PrintsNameAndTitle_FromTheNotice()
        {
            Assert.Equal("Bevel's title: New Adventurer",
                StockUiCheck.TitleLine(Inspect(self: false), id => id == MenuNoticeTable.CheckTitle ? "%s's title: %s" : null, Titles));
        }

        [Fact]
        public void OurOwn_NoLine()
        {
            // A /check <me> and the zone-in copy both come with MyFlag set; retail prints no title line for either.
            Assert.Null(StockUiCheck.TitleLine(Inspect(self: true), _ => "%s's title: %s", Titles));
        }

        [Fact]
        public void WithoutTheNoticeTable_TheTypedCopy()
        {
            Assert.Equal("Bevel's title: New Adventurer", StockUiCheck.TitleLine(Inspect(self: false), null, Titles));
        }

        [Fact]
        public void UnknownTitle_LeavesTheTitleEmpty()
        {
            Assert.Equal("Bevel's title: ", StockUiCheck.TitleLine(Inspect(self: false, title: 9999), null, Titles));
        }

        [Fact]
        public void RetailData_BevelsLine()
        {
            RetailData.SkipIfMissing();
            var rm = new ResourceManager(RetailData.GameDirectory ?? string.Empty);
            var notices = MenuNoticeTable.Load(rm.LoadDatBytes)!;
            Assert.Equal("%s's title: %s", notices[MenuNoticeTable.CheckTitle]);
            var titles = rm.GetDMsgTable(DMsgCategory.Titles)!;
            string? Title(int id) => id < titles.Records.Count ? titles.Records[id].PrimaryText : null;
            Assert.Equal("Bevel's title: New Adventurer", StockUiCheck.TitleLine(Inspect(self: false), id => notices[id], Title));
        }

        [Fact]
        public void Session_PrintsTheLineForAnotherPlayersCheckOnly()
        {
            string name = "CheckTitle_" + Guid.NewGuid().ToString("N");
            string path = CameraConfigSessionTests.SettingsPath(name);
            try
            {
                using var session = new CharacterSession(name, 1001, "fixture", new SessionNetworkManager("127.0.0.1", 54230), new InputProfileHub(new InputProfile()));
                session.ActionService.Menus.TitleName = Titles;
                var lines = new List<(ChatLogChannel, string)>();
                session.Chat.Log.LineAdded += line => lines.Add((line.Channel, line.Text));

                session.Commands.Inspect.Apply(Inspect(self: true));
                Assert.Empty(lines);
                session.Commands.Inspect.Apply(Inspect(self: false));
                Assert.Equal(new[] { (ChatLogChannel.System, "Bevel's title: New Adventurer") }, lines);
            }
            finally { CameraConfigSessionTests.DeleteSettings(path); }
        }
    }
}
