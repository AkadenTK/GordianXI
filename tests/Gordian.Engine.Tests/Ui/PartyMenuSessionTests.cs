// tests/Gordian.Engine.Tests/Ui/PartyMenuSessionTests.cs
using System;
using System.Linq;
using Gordian.Core.Network;
using Gordian.Core.Resources.Ui;
using Gordian.Core.World;
using Gordian.Engine.Input;
using Gordian.Engine.Sessions;
using Gordian.Engine.Tests.Input;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Ui
{
    /// <summary>
    /// What the session tells the Party menu about the party (#1461, #1469), for a character who leads the alliance's second
    /// party: your own party is the one you are listed in, not party 0.
    /// </summary>
    public class PartyMenuSessionTests
    {
        private const uint Self = 1001;

        private static void WithSession(Action<CharacterSession> test)
        {
            string name = "PartyMenu_" + Guid.NewGuid().ToString("N");
            string path = CameraConfigSessionTests.SettingsPath(name);
            try
            {
                using var session = new CharacterSession(name, 1001, "fixture", new SessionNetworkManager("127.0.0.1", 54230), new InputProfileHub(new InputProfile()));
                session.LocalPlayer.ServerId = Self;
                test(session);
            }
            finally { CameraConfigSessionTests.DeleteSettings(path); }
        }

        private static PartyMember Member(uint id, string name, byte party, byte slot, bool leader = false, bool allianceLeader = false, bool quartermaster = false, bool synced = false) => new()
        {
            ServerId = id, Name = name, PartyNumber = party, MemberNumber = slot, IsLeader = leader, IsAllianceLeader = allianceLeader,
            IsQuartermaster = quartermaster, IsLevelSynced = synced,
        };

        [Fact]
        public void SecondPartysLeader_SeesTheirOwnParty()
        {
            WithSession(session =>
            {
                session.Party.UpsertMember(Member(2001, "Ledger", 0, 0, leader: true, allianceLeader: true, quartermaster: true, synced: true));
                session.Party.UpsertMember(Member(2002, "Fathom", 0, 1));
                session.Party.UpsertMember(Member(Self, "Caliper", 1, 0, leader: true));
                var menus = session.ActionService.Menus;

                // Alone in their party: nobody to lead or remove, whoever else is in the alliance.
                var context = menus.PartyContext!();
                Assert.True(context.IsLeader);
                Assert.True(context.InAlliance);
                Assert.Equal(0, context.OtherMembers);
                Assert.Empty(menus.Social!.PartyMembers(includeSelf: false));

                session.Party.UpsertMember(Member(1002, "Bevel", 1, 1));
                Assert.Equal(1, menus.PartyContext!().OtherMembers);
                Assert.Equal(new[] { "Bevel" }, menus.Social!.PartyMembers(includeSelf: false).Select(p => p.Name));
                // The other party's quartermaster and level sync are theirs.
                Assert.Null(menus.Social!.State.QuartermasterName);
                Assert.False(menus.Social!.State.LevelSynced);
            });
        }

        [Fact]
        public void LastPartyLeft_IsStillInAnAlliance()
        {
            WithSession(session =>
            {
                session.Party.UpsertMember(Member(Self, "Caliper", 0, 0, leader: true));
                Assert.False(session.ActionService.Menus.PartyContext!().InAlliance);
                session.Party.UpsertMember(Member(Self, "Caliper", 0, 0, leader: true, allianceLeader: true));
                Assert.True(session.ActionService.Menus.PartyContext!().InAlliance);
            });
        }

        /// <summary>An open Party list lights and greys its entries as the server's party packets come in.</summary>
        [Fact]
        public void OpenPartyList_FollowsTheParty()
        {
            WithSession(session =>
            {
                session.Party.UpsertMember(Member(Self, "Caliper", 0, 0, leader: true));
                var menus = session.ActionService.Menus;
                menus.Library = UiResourceLibrary.FromDefinitions(new[]
                {
                    StockUiPartyMenuTests.List(StockUiMenuEntries.MainMenu, 384, 48, UiAnchor.TopRight, 6),
                    StockUiPartyMenuTests.List(StockUiParty.LeaderMenu, 384, 48, UiAnchor.TopRight, 1, 2, 11, 12, 3, 4, 9, 10, 5, 6, 7, 8),
                });
                Assert.True(menus.OpenMainMenu());
                menus.Activate(); // Party
                var list = menus.Top!;
                Assert.Equal(StockUiParty.LeaderMenu, list.Name);
                Assert.True(list.IsGreyed(StockUiParty.RemoveMemberButton));

                session.Party.UpsertMember(Member(1002, "Bevel", 0, 1)); // joined
                Assert.False(list.IsGreyed(StockUiParty.RemoveMemberButton));
                Assert.False(list.IsGreyed(StockUiParty.LeaderDisbandButton));

                session.Party.UpsertMember(Member(Self, "Caliper", 0, 0, leader: true, allianceLeader: true)); // updated
                Assert.True(list.IsGreyed(StockUiParty.LeaderDisbandButton));

                Assert.Empty(list.LabelImages);
                session.Party.UpsertMember(Member(Self, "Caliper", 0, 0, leader: true, allianceLeader: true, synced: true));
                Assert.Contains(StockUiParty.LevelSyncButton, list.LabelImages.Keys); // "Lvl. Sync Off"

                session.Party.RemoveMember(1002); // left
                Assert.True(list.IsGreyed(StockUiParty.RemoveMemberButton));

                session.Party.ClearParty(); // disbanded
                Assert.False(list.IsGreyed(StockUiParty.LeaderDisbandButton));

                session.ActionService.SetTarget(new WorldEntity(0x101, 0x101, EntityType.Player) { Name = "Gemini" });
                Assert.False(list.IsGreyed(StockUiParty.AllianceButton));
                session.ActionService.SetTarget(null); // the target went away
                Assert.True(list.IsGreyed(StockUiParty.AllianceButton));
            });
        }

        [Fact]
        public void TargetedPlayer_LightsAlliance_AndAPetDoesNot()
        {
            WithSession(session =>
            {
                var menus = session.ActionService.Menus;
                Assert.False(menus.PartyContext!().PlayerTargeted);
                session.ActionService.SetTarget(new WorldEntity(0x101, 0x101, EntityType.Player) { Name = "Gemini" });
                Assert.True(menus.PartyContext!().PlayerTargeted);
                session.ActionService.SetTarget(new WorldEntity(0x102, 0x702, EntityType.Pet) { Name = "Azure" });
                Assert.False(menus.PartyContext!().PlayerTargeted);
            });
        }
    }
}
