// tests/Gordian.Core.Tests/Network/CommandAliasTests.cs
using System.Numerics;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources.Tables;
using Gordian.Core.World;
using Xunit;

namespace Gordian.Core.Tests.Network
{
    /// <summary>
    /// Retail's command aliases (#1286) and <c>/attack</c>'s subcommands (#1306), both from the client's own command help
    /// (<c>ROM/119/65.DAT</c>): an alias parses exactly as its long name does.
    /// </summary>
    public class CommandAliasTests
    {
        private readonly WorldState _world = new();

        public CommandAliasTests()
        {
            _world.UpsertEntity(new WorldEntity(12345, 42, EntityType.Player) { Name = "Tarudrake", Position = Vector3.Zero });
        }

        [Theory]
        [InlineData("/nin \"Utsusemi: Ichi\" <me>", "/ma \"Utsusemi: Ichi\" <me>")]
        [InlineData("/ninjutsu \"Utsusemi: Ichi\" <me>", "/ma \"Utsusemi: Ichi\" <me>")]
        [InlineData("/song \"Mage's Ballad\" <me>", "/ma \"Mage's Ballad\" <me>")]
        [InlineData("/so \"Mage's Ballad\" Tarudrake", "/ma \"Mage's Ballad\" Tarudrake")]
        [InlineData("/range <t>", "/ra <t>")]
        [InlineData("/throw <t>", "/ra <t>")]
        [InlineData("/c <t>", "/check <t>")]
        [InlineData("/c Tarudrake", "/check Tarudrake")]
        [InlineData("/h", "/help")]
        [InlineData("/smes", "/servmes")]
        [InlineData("/blist add Tarudrake", "/blacklist add Tarudrake")]
        [InlineData("/inv on", "/invite on")]
        [InlineData("/inv Tarudrake", "/invite Tarudrake")]
        [InlineData("/partycmd add Tarudrake", "/pcmd add Tarudrake")]
        [InlineData("/partycmd leave", "/pcmd leave")]
        [InlineData("/alliancecmd breakup", "/acmd breakup")]
        [InlineData("/nod", "/yes")]
        [InlineData("/nod Tarudrake motion", "/yes Tarudrake motion")]
        [InlineData("/upset", "/disgusted")]
        public void Alias_ParsesAsItsLongName(string alias, string longName)
        {
            var a = ChatCommandRouter.Parse(alias, ChatSendKind.Say, _world);
            var l = ChatCommandRouter.Parse(longName, ChatSendKind.Say, _world);
            Assert.NotEqual(ChatCommandResultKind.Unrecognized, a.Kind);
            Assert.Equal(l.Kind, a.Kind);
            Assert.Equal(l.Message, a.Message);
            Assert.Equal(l.TargetName, a.TargetName);
            Assert.Equal(l.TargetServerId, a.TargetServerId);
            Assert.Equal(l.ActionParam, a.ActionParam);
            Assert.Equal(l.Rest, a.Rest);
            Assert.Equal(l.Emote, a.Emote);
            Assert.Equal(l.Mode, a.Mode);
        }

        [Theory]
        [InlineData("/ma Cure <me>", 0)]
        [InlineData("/nin \"Utsusemi: Ichi\" <me>", SpellRecord.NinjutsuKind)]
        [InlineData("/ninjutsu", SpellRecord.NinjutsuKind)]
        [InlineData("/song \"Mage's Ballad\" <me>", SpellRecord.SongKind)]
        [InlineData("/so", SpellRecord.SongKind)]
        public void NinjutsuAndSong_NameTheKindTheyCast(string input, int kind)
        {
            Assert.Equal(kind, ChatCommandRouter.Parse(input, ChatSendKind.Say, _world).SpellKind);
        }

        [Theory]
        [InlineData("/attack off")]
        [InlineData("/a OFF")]
        public void AttackOff_Disengages(string input)
        {
            Assert.Equal(ChatCommandResultKind.CombatAttackOff, ChatCommandRouter.Parse(input, ChatSendKind.Say, _world).Kind);
        }

        [Theory]
        [InlineData("/attack on")]
        [InlineData("/a On")]
        public void AttackOn_EngagesTheCurrentTarget(string input)
        {
            var res = ChatCommandRouter.Parse(input, ChatSendKind.Say, _world);
            Assert.Equal(ChatCommandResultKind.CombatAttack, res.Kind);
            Assert.Equal(string.Empty, res.TargetName);
            Assert.Equal(0u, res.TargetServerId);
            Assert.Equal(RestMode.On, res.Rest);
        }

        [Theory]
        [InlineData("/attack", RestMode.Toggle)]
        [InlineData("/a", RestMode.Toggle)]
        [InlineData("/attack Tarudrake", RestMode.On)]
        [InlineData("/a <t>", RestMode.On)]
        public void Attack_WithNothingAfterIt_Toggles(string input, RestMode mode)
        {
            var res = ChatCommandRouter.Parse(input, ChatSendKind.Say, _world);
            Assert.Equal(ChatCommandResultKind.CombatAttack, res.Kind);
            Assert.Equal(mode, res.Rest);
        }
    }
}
