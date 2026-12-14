// src/Gordian.Engine/Actions/PlayerActionService.PreCheck.cs
using System;
using System.Collections.Generic;
using Gordian.Core.Animation;
using Gordian.Core.Diagnostics;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Core.World;
using Gordian.Engine.Ui;

namespace Gordian.Engine.Actions
{
    /// <summary>
    /// The opt-in pre-check (#627, <c>/precheck</c>): a spell, job ability or weapon skill the server is sure to decline is
    /// refused at once, with the server's own lines, and nothing is sent. Retail sends every one of these and lets the server
    /// answer (retail under Ashita on local LSB, 2026-12-12: recasts however close to ready, 0 TP, Stone on yourself, silence,
    /// amnesia), so it is off by default. Only refusals with a known server reply are covered: while resting, mounted or
    /// held by stun, sleep, petrification or terror LSB drops the action without a word, so the pre-check leaves those to
    /// it, and the MP check is left out because LSB's cost takes gear modifiers and a random free cast the client cannot
    /// know (<c>battleutils::CalculateSpellCost</c>). Among the checks it makes, the order and messages follow LandSandBoat
    /// (https://github.com/LandSandBoat/server: <c>player_controller.cpp</c>, <c>magic_state.cpp</c>,
    /// <c>ability_state.cpp</c>, <c>char_entity.cpp</c> <c>applyTargetRestrictions</c>).
    /// </summary>
    public sealed partial class PlayerActionService
    {
        /// <summary>
        /// Raised with each line of a local refusal, as the server would send it (S2C 0x029): the chat log prints it as it
        /// prints the server's battle messages.
        /// </summary>
        public event Action<CombatMessageRecord>? LocalBattleMessage;

        /// <summary>
        /// A recast must have more than this left to be refused; a press inside it still goes to the server. PROVISIONAL: the
        /// round trip, one LandSandBoat tick (400 ms), and S2C 0x119's whole seconds against the server's own clock.
        /// </summary>
        public static readonly TimeSpan RecastSlack = TimeSpan.FromSeconds(2);

        /// <summary>Battle messages (LandSandBoat <c>data/enums/msg_basic.yaml</c>) the pre-check prints.</summary>
        internal const ushort UnableToCastMessage = 18, UnableToCastSpellsMessage = 49, UnableToUseJobAbilityMessage = 88,
            UnableToUseWeaponSkillsMessage = 191, NotEnoughTpMessage = 192, TimeLeftMessage = 202, CannotAttackTargetMessage = 446;

        /// <summary>Status effects that block an action outright: silence and mute (spells), amnesia (job abilities and weapon skills).</summary>
        internal const ushort SilenceStatus = 6, AmnesiaStatus = 16, MuteStatus = 29;

        /// <summary>
        /// Recast ids of abilities with charges (LandSandBoat <c>sql/abilities_charges.sql</c>: Ready / Sic 102, Quick Draw 195,
        /// Stratagems 231). Their S2C 0x119 timer is not the time to the next charge, so they are left to the server.
        /// </summary>
        private static readonly HashSet<int> ChargedRecastIds = new() { 102, 195, 231 };

        /// <summary>The TP a weapon skill needs (LandSandBoat <c>CPlayerController::WeaponSkill</c>).</summary>
        private const int WeaponSkillTp = 1000;

        /// <summary>
        /// Whether the pre-check refused the action: when it is on and the server is sure to decline, raises
        /// <see cref="LocalBattleMessage"/> with the server's lines and returns true, and the caller sends nothing.
        /// </summary>
        private bool RefusedLocally(ActionKind kind, ushort id, uint targetId)
        {
            if (!_uiSettings.IsOn(StockUiSettingKey.ActionPreCheck)) return false;
            var lines = PreCheck(kind, id, targetId);
            if (lines.Count == 0) return false;
            var catalog = Catalog;
            GordianLog.Info(LogCategories.Action, $"Not sending {Describe(kind)} {catalog?.Name(kind, id) ?? $"#{id}"}: the server would decline it (pre-check, message {lines[0].MessageId}).");
            foreach (var line in lines) LocalBattleMessage?.Invoke(line);
            return true;
        }

        /// <summary>The server's lines for an action it is sure to decline, in the order it checks; empty when it may go.</summary>
        private List<CombatMessageRecord> PreCheck(ActionKind kind, ushort id, uint targetId)
        {
            var lines = new List<CombatMessageRecord>();
            if (ServerDropsActions()) return lines;
            var combat = Combat;
            var catalog = Catalog;
            bool onSelf = targetId != 0 && targetId == _localPlayer.ServerId;
            bool enemyOnly = TargetFlagsOf(catalog, kind, id) is var flags && flags != ActionTargetFlags.None
                && (flags & ~ActionTargetFlags.NoTrust) == ActionTargetFlags.Enemy;
            switch (kind)
            {
                case ActionKind.Spell:
                    if (combat != null && combat.GetSpellRecastRemaining(id) > RecastSlack && !combat.IsSpellRecastStale(id)) lines.Add(Line(UnableToCastMessage));
                    else if (onSelf && enemyOnly) lines.Add(Line(CannotAttackTargetMessage));
                    else if (_localPlayer.HasStatusEffect(SilenceStatus) || _localPlayer.HasStatusEffect(MuteStatus)) lines.Add(Line(UnableToCastSpellsMessage, id));
                    break;
                case ActionKind.JobAbility:
                    if (combat != null && catalog?.GetJobAbility(id) is { } ability && !ChargedRecastIds.Contains(ability.RecastId)
                        && combat.GetAbilityRecastRemaining(ability.RecastId) is var left && left > RecastSlack)
                    {
                        lines.Add(Line(UnableToUseJobAbilityMessage));
                        lines.Add(Line(TimeLeftMessage, (uint)Math.Ceiling(left.TotalSeconds)));
                    }
                    else if (onSelf && enemyOnly) lines.Add(Line(CannotAttackTargetMessage));
                    else if (_localPlayer.HasStatusEffect(AmnesiaStatus)) lines.Add(Line(UnableToUseJobAbilityMessage));
                    break;
                case ActionKind.WeaponSkill:
                    // LandSandBoat first answers a weapon skill the character can't use now (190), which the client can't
                    // word for every case: those go to the server.
                    if (!_localPlayer.HasWeaponSkill(id)) break;
                    if (_localPlayer.HasStatusEffect(AmnesiaStatus)) lines.Add(Line(UnableToUseWeaponSkillsMessage));
                    else if (_localPlayer.CurrentTp < WeaponSkillTp) lines.Add(Line(NotEnoughTpMessage));
                    else if (onSelf && enemyOnly) lines.Add(Line(CannotAttackTargetMessage));
                    break;
            }
            return lines;
        }

        /// <summary>
        /// Whether LandSandBoat would drop an action without a word, or answer it with another line: resting, synthesizing
        /// or mounted (its C2S 0x01A check drops the packet), and held by sleep, stun, petrification or terror, dead, or
        /// stopped by the server's motion stop (<c>CPlayerController</c> lets nothing start when the character cannot act).
        /// The pre-check stays out of these and the action goes to the server as retail sends it.
        /// </summary>
        private bool ServerDropsActions() =>
            _localPlayer.ServerStatus is RestPosture.StatusHealing or RestPosture.StatusSynthesis
            || _localPlayer.IsMounted
            || _localPlayer.MovementHold == PlayerMovementHold.Immobile;

        /// <summary>A battle message from the character to itself, as LandSandBoat sends each of these refusals.</summary>
        private CombatMessageRecord Line(ushort messageId, uint param = 0)
        {
            ushort self = SelfIndex;
            return new CombatMessageRecord
            {
                CasterId = _localPlayer.ServerId, TargetId = _localPlayer.ServerId, CasterIndex = self, TargetIndex = self,
                Param = param, MessageId = messageId,
            };
        }

        /// <summary>
        /// Handles <c>/precheck [on|off]</c> (#627): no argument toggles; the setting is saved with the character's settings.
        /// </summary>
        public PlayerActionResult ApplyPreCheckCommand(string args)
        {
            const ChatCommandResultKind Kind = ChatCommandResultKind.ActionPreCheckToggle;
            string word = args.Trim().ToLowerInvariant();
            bool on;
            if (word == "on") on = true;
            else if (word == "off") on = false;
            else if (word.Length == 0) on = !_uiSettings.IsOn(StockUiSettingKey.ActionPreCheck);
            else return PlayerActionResult.Warn("Usage: /precheck [on|off]", Kind);
            _uiSettings.SetValue(StockUiSettingKey.ActionPreCheck, on ? 1 : 0);
            return PlayerActionResult.Ok(on
                ? "Pre-check: on (a spell, ability or weapon skill the server would decline is refused at once)."
                : "Pre-check: off.", Kind);
        }
    }
}
