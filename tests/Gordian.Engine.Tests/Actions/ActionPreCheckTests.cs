// tests/Gordian.Engine.Tests/Actions/ActionPreCheckTests.cs
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Gordian.Core.Animation;
using Gordian.Core.Config;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Core.World;
using Gordian.Engine.Actions;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Actions
{
    /// <summary>
    /// #627: a weapon skill out of battle is refused as retail refuses it, and the opt-in pre-check (<c>/precheck</c>) refuses
    /// a spell, job ability or weapon skill the server is sure to decline with the server's own lines, sending nothing.
    /// </summary>
    public class ActionPreCheckTests
    {
        private const uint SelfId = 0x01020304, HareId = 0x02020202;
        private const ushort SelfIndex = 10, HareIndex = 25;
        private const byte ProvokeRecastId = 5;

        private readonly WorldState _world = new();
        private readonly LocalPlayerState _localPlayer = new() { ServerId = SelfId };
        private readonly CombatState _combat = new();
        private readonly PartyState _party = new();
        private readonly ChatPacketModule _chat;
        private readonly List<byte[]> _sent = new();
        private readonly List<CombatMessageRecord> _lines = new();
        private readonly PlayerActionService _service;

        public ActionPreCheckTests()
        {
            Task Capture(ReadOnlyMemory<byte> mem, bool urgent)
            {
                lock (_sent) _sent.Add(mem.ToArray());
                return Task.CompletedTask;
            }
            var profile = new SessionProfile();
            _chat = new ChatPacketModule(Capture);
            _service = new PlayerActionService(profile, _world, _localPlayer,
                new CombatPacketModule(_combat, _localPlayer, Capture), _chat,
                new PartyPacketModule(_party, Capture), new EntityPacketModule(_world, _localPlayer, Capture),
                new LifecyclePacketModule(profile, Capture), Capture)
            {
                Catalog = TestCatalog.Build(),
            };
            _service.LocalBattleMessage += line => _lines.Add(line);
            TestCatalog.TeachEverything(_localPlayer, JobId.RedMage, JobId.Warrior);
            _world.UpsertEntity(new WorldEntity(SelfId, SelfIndex, EntityType.Player) { Name = "Gemini", Position = new Vector3(10, 5, 20) });
            _world.UpsertEntity(new WorldEntity(HareId, HareIndex, EntityType.Monster) { Name = "Forest_Hare", Position = new Vector3(11, 5, 20), Hpp = 100 });
            _service.SetTargetByName("Forest_Hare");
        }

        private int ActionsSent
        {
            get
            {
                lock (_sent) return _sent.Count(p => (BinaryPrimitives.ReadUInt16LittleEndian(p) & 0x1FF) == 0x01A);
            }
        }

        private void PreCheck(bool on) => _service.UiSettings.SetValue(StockUiSettingKey.ActionPreCheck, on ? 1 : 0);

        private void SetTp(short tp) => _localPlayer.UpdateVitals(1000, 500, tp);

        private void SetStatus(ushort effectId) => _localPlayer.BuffIcons[0] = (byte)effectId;

        /// <summary>S2C 0x119 with one recast slot: <paramref name="recastId"/> with <paramref name="seconds"/> left.</summary>
        private void SetAbilityRecast(byte recastId, ushort seconds)
        {
            var payload = new byte[256];
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(8), seconds);
            payload[8 + 3] = recastId;
            _combat.UpdateRecasts(new S2C_0x119_AbilRecast(payload));
        }

        /// <summary>Runs a line, and returns the message ids of the pre-check's lines and whether an action went out.</summary>
        private async Task<(string Messages, bool Sent)> Run(string line)
        {
            _lines.Clear();
            int before = ActionsSent;
            await _service.ExecuteCommandAsync(line);
            return (Ids(_lines.Select(l => l.MessageId).ToArray()), ActionsSent > before);
        }

        private static string Ids(params ushort[] messages) => string.Join(",", messages);

        /// <summary>
        /// Retail refuses a typed weapon skill out of battle on a monster, on yourself and with no target with "You can only
        /// use that command during battle." and sends nothing, pre-check or not (#627's retail table, 2026-12-10).
        /// </summary>
        [Theory]
        [InlineData("/ws \"Fast Blade\" <t>")]
        [InlineData("/ws \"Fast Blade\" <me>")]
        [InlineData("/ws Fast Blade Forest_Hare")]
        [InlineData("/ws \"Fast Blade\"")]
        public async Task WeaponSkillOutOfBattle_IsOnlyDuringBattle_WithOrWithoutATarget(string line)
        {
            SetTp(3000);
            int before = ActionsSent;
            var result = await _service.ExecuteCommandAsync(line);
            Assert.Equal((PlayerActionResultKind.Warning, PlayerActionService.OnlyDuringBattleText), (result.Kind, result.Message));
            Assert.Equal(before, ActionsSent);

            _combat.Engage(HareId, HareIndex);
            if (line.EndsWith("\"", StringComparison.Ordinal)) return; // engaged with no target: the command error (#1064)
            Assert.True((await _service.ExecuteCommandAsync(line)).Success);
            Assert.Equal(before + 1, ActionsSent);
        }

        /// <summary>Off (the default) the pre-check refuses nothing: every one of these goes to the server, as in retail.</summary>
        [Fact]
        public async Task Off_EverythingGoesToTheServer()
        {
            Assert.False(_service.UiSettings.IsOn(StockUiSettingKey.ActionPreCheck));
            _combat.Engage(HareId, HareIndex);
            SetTp(0);
            SetAbilityRecast(ProvokeRecastId, 591);
            _combat.SetSpellRecast(TestCatalog.Fire, 30);
            foreach (string line in new[] { "/ws \"Fast Blade\" <t>", "/ja Provoke <t>", "/ma Fire <t>", "/ma Fire <me>" })
            {
                Assert.Equal((string.Empty, true), await Run(line));
            }
            SetStatus(PlayerActionService.SilenceStatus);
            Assert.Equal((string.Empty, true), await Run("/ma Cure <me>"));
        }

        /// <summary>
        /// A job ability on recast: "Unable to use job ability." then "Time left" with the seconds rounded up, as LandSandBoat
        /// sends them (<c>CPlayerController::Ability</c>); inside the slack it goes to the server.
        /// </summary>
        [Fact]
        public async Task JobAbilityOnRecast_IsRefusedWithTheTimeLeft_ButNotInsideTheSlack()
        {
            PreCheck(true);
            SetAbilityRecast(ProvokeRecastId, 591);
            Assert.Equal((Ids(PlayerActionService.UnableToUseJobAbilityMessage, PlayerActionService.TimeLeftMessage), false), await Run("/ja Provoke <t>"));
            Assert.InRange(_lines[1].Param, 590u, 591u);
            Assert.True(_lines.All(l => l.CasterId == SelfId && l.TargetId == SelfId && l.TargetIndex == SelfIndex));

            SetAbilityRecast(ProvokeRecastId, 1);
            Assert.Equal((string.Empty, true), await Run("/ja Provoke <t>"));
        }

        /// <summary>
        /// An ability with charges (Stratagems, recast id 231) goes to the server however long its S2C 0x119 timer is: the timer
        /// is not the time to the next charge (LandSandBoat <c>sql/abilities_charges.sql</c>).
        /// </summary>
        [Fact]
        public async Task ChargedAbility_GoesToTheServer_WhateverItsTimer()
        {
            PreCheck(true);
            SetAbilityRecast(231, 240);
            Assert.Equal((string.Empty, true), await Run("/ja Penury <me>"));
        }

        /// <summary>A spell on recast: "Unable to cast spells at this time."; inside the slack, or ready, it goes.</summary>
        [Fact]
        public async Task SpellOnRecast_IsUnableToCast_ButNotInsideTheSlack()
        {
            PreCheck(true);
            _combat.SetSpellRecast(TestCatalog.Fire, 21);
            Assert.Equal((Ids(PlayerActionService.UnableToCastMessage), false), await Run("/ma Fire <t>"));
            _combat.SetSpellRecast(TestCatalog.Fire, 1);
            Assert.Equal((string.Empty, true), await Run("/ma Fire <t>"));
        }

        /// <summary>
        /// LandSandBoat's <c>resetRecasts</c> (Revitalizer, <c>!reset</c>) clears spell and ability recasts but sends only S2C
        /// 0x119: once a running ability timer is cleared early, an older spell recast goes to the server; a recast the server
        /// starts after it is refused again, and an ability timer that simply ran out changes nothing.
        /// </summary>
        [Fact]
        public async Task SpellRecast_AfterTheServerClearsRecasts_GoesToTheServer()
        {
            PreCheck(true);
            SetAbilityRecast(ProvokeRecastId, 1);
            _combat.SetSpellRecast(TestCatalog.Fire, 30);
            SetAbilityRecast(0, 0);
            Assert.Equal((Ids(PlayerActionService.UnableToCastMessage), false), await Run("/ma Fire <t>"));

            SetAbilityRecast(ProvokeRecastId, 591);
            SetAbilityRecast(0, 0);
            Assert.Equal((string.Empty, true), await Run("/ma Fire <t>"));

            _combat.SetSpellRecast(TestCatalog.Fire, 30);
            Assert.Equal((Ids(PlayerActionService.UnableToCastMessage), false), await Run("/ma Fire <t>"));
        }

        /// <summary>
        /// Resting, synthesizing, mounted or asleep, LandSandBoat drops the action without a word, so the pre-check prints
        /// nothing and the action goes out as retail sends it.
        /// </summary>
        [Theory]
        [InlineData(RestPosture.StatusHealing, 0)]
        [InlineData(RestPosture.StatusSynthesis, 0)]
        [InlineData(MountAppearance.StatusChocobo, 0)]
        [InlineData(0, StatusEffectHolds.Sleep)]
        public async Task WhereTheServerDropsActions_NothingIsRefused(byte serverStatus, ushort effectId)
        {
            PreCheck(true);
            _localPlayer.ApplyLoginStatus(new LoginStatus(serverStatus, 100, 0));
            if (effectId != 0) SetStatus(effectId);
            Assert.Equal((string.Empty, true), await Run("/ma Fire <me>"));
        }

        /// <summary>
        /// An action only for enemies, aimed at yourself: "You cannot attack that target." (retail, Stone on self); an action
        /// that may take you goes.
        /// </summary>
        [Fact]
        public async Task EnemyOnlyActionOnYourself_CannotAttackThatTarget()
        {
            PreCheck(true);
            Assert.Equal((Ids(PlayerActionService.CannotAttackTargetMessage), false), await Run("/ma Fire <me>"));
            Assert.Equal((Ids(PlayerActionService.CannotAttackTargetMessage), false), await Run("/ja Provoke <me>"));
            _combat.Engage(HareId, HareIndex);
            SetTp(1000);
            Assert.Equal((Ids(PlayerActionService.CannotAttackTargetMessage), false), await Run("/ws \"Fast Blade\" <me>"));

            Assert.Equal((string.Empty, true), await Run("/ma Cure <me>"));
            Assert.Equal((string.Empty, true), await Run("/ja Berserk <me>"));
            Assert.Equal((string.Empty, true), await Run("/ma Fire <t>"));
        }

        /// <summary>Silence and mute stop spells ("Gemini is unable to cast spells."); amnesia stops job abilities, not spells.</summary>
        [Theory]
        [InlineData(PlayerActionService.SilenceStatus)]
        [InlineData(PlayerActionService.MuteStatus)]
        public async Task SilenceAndMute_AreUnableToCastSpells(ushort status)
        {
            PreCheck(true);
            SetStatus(status);
            Assert.Equal((Ids(PlayerActionService.UnableToCastSpellsMessage), false), await Run("/ma Cure <me>"));
            Assert.Equal(TestCatalog.Cure, _lines[0].Param);
            Assert.Equal((string.Empty, true), await Run("/ja Berserk <me>"));
        }

        /// <summary>Amnesia: "Unable to use job ability." for a job ability, "Gemini is unable to use weapon skills." for a weapon skill.</summary>
        [Fact]
        public async Task Amnesia_StopsJobAbilitiesAndWeaponSkills()
        {
            PreCheck(true);
            SetStatus(PlayerActionService.AmnesiaStatus);
            Assert.Equal((Ids(PlayerActionService.UnableToUseJobAbilityMessage), false), await Run("/ja Berserk <me>"));
            _combat.Engage(HareId, HareIndex);
            SetTp(3000);
            Assert.Equal((Ids(PlayerActionService.UnableToUseWeaponSkillsMessage), false), await Run("/ws \"Fast Blade\" <t>"));
            Assert.Equal((string.Empty, true), await Run("/ma Cure <me>"));
        }

        /// <summary>A weapon skill engaged under 1000 TP: "Gemini does not have enough TP."; at 1000 it goes.</summary>
        [Fact]
        public async Task WeaponSkillUnder1000Tp_IsNotEnoughTp()
        {
            PreCheck(true);
            _combat.Engage(HareId, HareIndex);
            SetTp(999);
            Assert.Equal((Ids(PlayerActionService.NotEnoughTpMessage), false), await Run("/ws \"Fast Blade\" <t>"));
            SetTp(1000);
            Assert.Equal((string.Empty, true), await Run("/ws \"Fast Blade\" <t>"));

            // One the character doesn't have (S2C 0x0AC) gets the server's own answer, which comes before the TP check.
            _localPlayer.UpdateFromCommandData(new S2C_0x0AC_CommandData(new byte[224]));
            SetTp(0);
            Assert.Equal((string.Empty, true), await Run("/ws \"Fast Blade\" <t>"));
        }

        /// <summary>The checks run on every path to the server, not only typed lines: here the send methods the menus and cursor use.</summary>
        [Fact]
        public async Task SendMethods_AreChecked_AndReturnAnEmptyWarning()
        {
            PreCheck(true);
            _combat.SetSpellRecast(TestCatalog.Fire, 30);
            var result = await _service.CastMagicAsync(TestCatalog.Fire, HareId, HareIndex);
            Assert.Equal((PlayerActionResultKind.Warning, string.Empty), (result.Kind, result.Message));
            Assert.Equal(0, ActionsSent);
        }

        /// <summary>The log prints a refusal's lines as it prints the same S2C 0x029 from the server: text, channel and colour.</summary>
        [Fact]
        public async Task RefusalLines_PrintAsTheServersBattleMessages()
        {
            var log = new StockUiChat();
            var printed = new List<ChatLogLine>();
            log.Log.LineAdded += printed.Add;
            log.Attach(_chat, _party, _combat, _service.Menus, id => id == SelfId ? "Gemini" : null);
            _service.LocalBattleMessage += log.AddBattleMessage;
            PreCheck(true);
            SetAbilityRecast(ProvokeRecastId, 205);

            await Run("/ja Provoke <t>");
            var local = printed.ToList();
            printed.Clear();
            foreach (var line in _lines) _combat.RecordBattleMessage(line);

            Assert.Equal(2, local.Count);
            Assert.Equal(printed.Select(l => (l.Text, l.Channel, l.FontColor)), local.Select(l => (l.Text, l.Channel, l.FontColor)));
        }

        /// <summary><c>/precheck</c> toggles; <c>on</c> and <c>off</c> set it; anything else is its usage line.</summary>
        [Fact]
        public async Task PreCheckCommand_TogglesAndSets()
        {
            Assert.True((await _service.ExecuteCommandAsync("/precheck")).Success);
            Assert.True(_service.UiSettings.IsOn(StockUiSettingKey.ActionPreCheck));
            await _service.ExecuteCommandAsync("/precheck on");
            Assert.True(_service.UiSettings.IsOn(StockUiSettingKey.ActionPreCheck));
            await _service.ExecuteCommandAsync("/precheck OFF");
            Assert.False(_service.UiSettings.IsOn(StockUiSettingKey.ActionPreCheck));
            var usage = await _service.ExecuteCommandAsync("/precheck maybe");
            Assert.Equal((PlayerActionResultKind.Warning, "Usage: /precheck [on|off]"), (usage.Kind, usage.Message));
            Assert.False(_service.UiSettings.IsOn(StockUiSettingKey.ActionPreCheck));
        }
    }
}
