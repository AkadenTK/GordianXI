// tests/Gordian.Engine.Tests/Ui/StockUiTradeCursorSessionTests.cs
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Gordian.Core.Network;
using Gordian.Core.World;
using Gordian.Engine.Actions;
using Gordian.Engine.Sessions;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Ui
{
    /// <summary>The session's wiring of Trade's sub-target cursor (#756): where it starts, what it may land on, its help line.</summary>
    public class StockUiTradeCursorSessionTests
    {
        private const uint SelfId = 0x0102_0304, RabbitId = 0x0100_0022, NpcId = 0x0100_0042, PlayerId = 0x0103_0000,
            TrustId = 0x0100_0700, PetId = 0x0100_0701, DoorId = 0x0100_0050;

        private static CharacterSession NewSession()
        {
            var net = new SessionNetworkManager("127.0.0.1", 54231) { CurrentState = SessionState.ActiveInWorld };
            var session = new CharacterSession("TradeCursorTester" + Guid.NewGuid().ToString("N")[..6], 77, "acct", net);
            session.LocalPlayer.ServerId = SelfId;
            session.World.UpsertEntity(new WorldEntity(SelfId, 10, EntityType.Player) { Name = "Tester", Position = Vector3.Zero });
            session.World.UpsertEntity(new WorldEntity(RabbitId, 34, EntityType.Monster) { Name = "Wild Rabbit", Position = new Vector3(2, 0, 0), Hpp = 100 });
            // A trust, a pet and a door nearer than any NPC: the cursor's flags take them, Trade does not.
            session.World.UpsertEntity(new WorldEntity(TrustId, 0x700, EntityType.Trust) { Name = "Shantotto", Position = new Vector3(1, 0, 0) });
            session.World.UpsertEntity(new WorldEntity(PetId, 0x701, EntityType.Pet) { Name = "Carbuncle", Position = new Vector3(1.5f, 0, 0) });
            session.World.UpsertEntity(new WorldEntity(DoorId, 0x50, EntityType.Door) { Name = "Door", Position = new Vector3(2.5f, 0, 0) });
            session.World.UpsertEntity(new WorldEntity(NpcId, 66, EntityType.Npc) { Name = "Ceraule", Position = new Vector3(4, 0, 0) });
            session.World.UpsertEntity(new WorldEntity(PlayerId, 1025, EntityType.Player) { Name = "Caliper", Position = new Vector3(5, 0, 0) });
            return session;
        }

        [Fact]
        public async Task OnYourself_TheCursorStartsOnYou_TakesPlayersAndNpcs_AndConfirmHandsBackThePick()
        {
            using var session = NewSession();
            var actions = session.ActionService;
            var picked = new List<uint>();
            Assert.True(actions.Menus.TradeSubTarget!(SelfId, StockUiTrade.SelectTargetHelp, picked.Add));
            var cursor = actions.SubTargeting;
            Assert.NotNull(cursor);
            Assert.Equal(SelfId, cursor!.Current.ServerId); // retail starts on yourself, though Confirm refuses you
            Assert.Equal(StockUiTrade.Title, cursor.Name);
            Assert.Equal(StockUiTrade.SelectTargetHelp, cursor.Help);
            Assert.Equal(ActionTargetFlags.Player | ActionTargetFlags.Npc, cursor.Allowed);
            Assert.False(actions.MoveSubTarget(RabbitId)); // a monster is not a trade partner
            Assert.False(actions.MoveSubTarget(TrustId)); // nor a trust, a pet or a door
            Assert.False(actions.MoveSubTarget(PetId));
            Assert.False(actions.MoveSubTarget(DoorId));
            Assert.True(actions.MoveSubTarget(PlayerId));
            Assert.True(actions.MoveSubTarget(NpcId));
            Assert.False(actions.MoveSubTarget(SelfId)); // once left, yourself is not in the ring (retail)

            await actions.ConfirmSubTargetAsync();
            Assert.Equal(new[] { NpcId }, picked);
            Assert.Null(actions.SubTargeting);
        }

        [Fact]
        public void WithNothingTargeted_TheCursorStartsOnTheNearestPlayerOrNpc()
        {
            using var session = NewSession();
            Assert.True(session.ActionService.Menus.TradeSubTarget!(0, StockUiTrade.SelectTargetHelp, _ => { }));
            // The trust, pet, rabbit and door are all nearer, but none of them can trade.
            Assert.Equal(NpcId, session.ActionService.SubTargeting!.Current.ServerId);
        }
    }
}
