// src/Gordian.Core/Network/Packets/CombatPacketModule.cs
// Protocol specification referenced from LandSandBoat (https://github.com/LandSandBoat/server)
// and Atom0s XiPackets research (https://github.com/atom0s/XiPackets).

using System;
using System.Numerics;
using System.Threading.Tasks;
using Gordian.Core.Diagnostics;
using Gordian.Core.World;

namespace Gordian.Core.Network.Packets
{
    /// <summary>
    /// Packet domain module managing combat actions, auto-attack engagement, spell casting,
    /// abilities, weaponskills, emotes, status effects, and recast timers.
    /// Operates zero-allocation on the inbound socket pipeline.
    /// </summary>
    public sealed class CombatPacketModule
    {
        private readonly CombatState _combatState;
        private readonly LocalPlayerState _localPlayerState;
        private readonly Func<ReadOnlyMemory<byte>, bool, Task> _sendChunkCallback;
        private readonly Action<PacketDirection, ushort, ushort, ReadOnlySpan<byte>>? _logPacketCallback;
        private ushort _sequenceNumber;

        public CombatState State => _combatState;
        public bool LogOutboundOnRoute { get; set; } = true;

        public CombatPacketModule(
            CombatState combatState,
            LocalPlayerState localPlayerState,
            Func<ReadOnlyMemory<byte>, bool, Task> sendChunkCallback,
            Action<PacketDirection, ushort, ushort, ReadOnlySpan<byte>>? logPacketCallback = null)
        {
            _combatState = combatState ?? throw new ArgumentNullException(nameof(combatState));
            _localPlayerState = localPlayerState ?? throw new ArgumentNullException(nameof(localPlayerState));
            _sendChunkCallback = sendChunkCallback ?? throw new ArgumentNullException(nameof(sendChunkCallback));
            _logPacketCallback = logPacketCallback;
        }

        public void Register(IPacketDispatcher dispatcher)
        {
            ArgumentNullException.ThrowIfNull(dispatcher);

            dispatcher.Register(S2C_0x028_CombatAction.PacketId, HandleCombatAction);
            dispatcher.Register(S2C_0x029_BattleMessage.PacketId, HandleBattleMessage);
            dispatcher.Register(S2C_0x02D_BattleMessage2.PacketId, HandleBattleMessage2);
            dispatcher.Register(S2C_0x02F_Dig.PacketId, HandleDig);
            dispatcher.Register(S2C_0x058_Assist.PacketId, HandleAssist);
            dispatcher.Register(S2C_0x030_Effect.PacketId, HandleEffect);
            dispatcher.Register(S2C_0x0AA_MagicData.PacketId, HandleMagicData);
            dispatcher.Register(S2C_0x0AC_CommandData.PacketId, HandleCommandData);
            dispatcher.Register(S2C_0x119_AbilRecast.PacketId, HandleAbilRecast);
            dispatcher.Register(S2C_0x0F9_Res.PacketId, HandleRes);
        }

        public void Unregister(IPacketDispatcher dispatcher)
        {
            ArgumentNullException.ThrowIfNull(dispatcher);

            dispatcher.Unregister(S2C_0x028_CombatAction.PacketId);
            dispatcher.Unregister(S2C_0x029_BattleMessage.PacketId);
            dispatcher.Unregister(S2C_0x02D_BattleMessage2.PacketId);
            dispatcher.Unregister(S2C_0x02F_Dig.PacketId);
            dispatcher.Unregister(S2C_0x058_Assist.PacketId);
            dispatcher.Unregister(S2C_0x030_Effect.PacketId);
            dispatcher.Unregister(S2C_0x0AA_MagicData.PacketId);
            dispatcher.Unregister(S2C_0x0AC_CommandData.PacketId);
            dispatcher.Unregister(S2C_0x119_AbilRecast.PacketId);
            dispatcher.Unregister(S2C_0x0F9_Res.PacketId);
        }

        #region Inbound Packet Handlers

        private void HandleCombatAction(PacketHeader header, ReadOnlySpan<byte> payload)
        {
            var action = new S2C_0x028_CombatAction(payload);
            if (!action.IsValid) return;

            GordianLog.Debug(LogCategories.Combat, $"Action 0x028: Actor={action.ActorId:X8}, Category={action.Category}, ActionId={action.ActionId}, Targets={action.TargetCount}");

            // Update casting state if local player finishes or starts a spell
            if (_localPlayerState.ServerId != 0 && action.ActorId == _localPlayerState.ServerId)
            {
                if (action.Category == ActionCategory.MagicStart)
                {
                    _combatState.StartCasting((ushort)action.ActionId);
                }
                else if (action.Category == ActionCategory.MagicFinish)
                {
                    _combatState.FinishCasting();
                    // The header's info field is the spell's recast in seconds (category 4 only).
                    if (action.Recast > 0) _combatState.SetSpellRecast((ushort)action.ActionId, action.Recast);
                }
            }

            var record = action.ToRecord();
            if (record.Category == ActionCategory.SkillFinish)
            {
                foreach (var target in record.Targets)
                {
                    foreach (var result in target.Results)
                    {
                        if (result.HasProc)
                        {
                            GordianLog.Info(LogCategories.Combat, $"Skillchain {result.Skillchain} by 0x{record.ActorId:X8} on 0x{target.TargetId:X8}: {result.ProcParam} points (message {result.ProcMessageId})");
                        }
                    }
                }
            }
            _combatState.RecordAction(record);
        }

        /// <summary>
        /// S2C 0x058: the server picked the character's target (the <c>/assist</c> answer, or a new battle target). Only a
        /// packet about the local player is applied.
        /// </summary>
        private void HandleAssist(PacketHeader header, ReadOnlySpan<byte> payload)
        {
            var assist = new S2C_0x058_Assist(payload);
            if (!assist.IsValid) return;
            if (_localPlayerState.ServerId != 0 && assist.PlayerId != 0 && assist.PlayerId != _localPlayerState.ServerId)
            {
                GordianLog.Debug(LogCategories.Combat, $"Assist 0x058 for another character 0x{assist.PlayerId:X8} ignored.");
                return;
            }
            GordianLog.Debug(LogCategories.Combat, $"Assist 0x058: target 0x{assist.TargetId:X8}.");
            _combatState.ApplyAssistTarget(assist.TargetId);
        }

        private void HandleBattleMessage(PacketHeader header, ReadOnlySpan<byte> payload)
        {
            var msg = new S2C_0x029_BattleMessage(payload);
            if (!msg.IsValid) return;

            GordianLog.Debug(LogCategories.Combat, $"BattleMessage 0x029: Caster={msg.UniqueNoCas:X8}, Target={msg.UniqueNoTar:X8}, MsgId={msg.MessageNum}, Data={msg.Data}");

            var record = new CombatMessageRecord
            {
                CasterId = msg.UniqueNoCas,
                TargetId = msg.UniqueNoTar,
                CasterIndex = msg.ActIndexCas,
                TargetIndex = msg.ActIndexTar,
                Param = msg.Data,
                Value = msg.Data2,
                MessageId = msg.MessageNum,
                MessageType = msg.Type,
                IsEndOfCombat = false
            };

            _combatState.RecordBattleMessage(record);
        }

        private void HandleBattleMessage2(PacketHeader header, ReadOnlySpan<byte> payload)
        {
            var msg = new S2C_0x02D_BattleMessage2(payload);
            if (!msg.IsValid) return;

            GordianLog.Debug(LogCategories.Combat, $"BattleMessage2 0x02D: Caster={msg.UniqueNoCas:X8}, Target={msg.UniqueNoTar:X8}, MsgId={msg.MessageNum}, Data={msg.Data}");

            var record = new CombatMessageRecord
            {
                CasterId = msg.UniqueNoCas,
                TargetId = msg.UniqueNoTar,
                CasterIndex = msg.ActIndexCas,
                TargetIndex = msg.ActIndexTar,
                Param = msg.Data,
                Value = msg.Data2,
                MessageId = msg.MessageNum,
                MessageType = msg.Type,
                IsEndOfCombat = true
            };

            _combatState.RecordBattleMessage(record);
        }

        /// <summary>
        /// S2C 0x02F: an entity digs with its chocobo. <see cref="CombatState.DigReceived"/> plays the dig (the engine's
        /// <c>MountTransitions.PlayDig</c>). For the local player the client answers with C2S 0x063 once the dig animation is
        /// over; LandSandBoat ignores the answer, so it goes straight away.
        /// </summary>
        private void HandleDig(PacketHeader header, ReadOnlySpan<byte> payload)
        {
            var dig = new S2C_0x02F_Dig(payload);
            if (!dig.IsValid) return;

            GordianLog.Debug(LogCategories.Combat, $"Dig 0x02F: Target={dig.TargetId:X8}, Index={dig.TargetIndex}, Flags=0x{dig.Flags:X2}");
            _combatState.RecordDig(dig.TargetId, dig.TargetIndex);
            if (_localPlayerState.ServerId == 0 || dig.TargetId != _localPlayerState.ServerId) return;

            uint playerId = dig.TargetId;
            ushort playerIndex = dig.TargetIndex;
            _ = SendDigFinishedAsync(playerId, playerIndex);
        }

        private async Task SendDigFinishedAsync(uint playerId, ushort playerIndex)
        {
            try
            {
                byte[] buffer = new byte[16];
                ushort seq = ++_sequenceNumber;
                int length = CombatPacketBuilder.BuildDigFinishedRequest(buffer, seq, playerId, playerIndex);

                LogOutbound(0x063, seq, buffer.AsSpan(4, length - 4));
                await _sendChunkCallback(buffer.AsMemory(0, length), false).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                GordianLog.Error(LogCategories.Combat, $"Dig finished (0x063) send failed: {ex.Message}", ex);
            }
        }

        private void HandleEffect(PacketHeader header, ReadOnlySpan<byte> payload)
        {
            var effect = new S2C_0x030_Effect(payload);
            if (!effect.IsValid) return;

            GordianLog.Debug(LogCategories.Effect, $"Effect 0x030: Target={effect.UniqueNo:X8}, EffectNum={effect.EffectNum}, Type={effect.Type}");
            _combatState.SetCraftEffect(new CraftEffectInfo(effect.UniqueNo, effect.ActIndex, effect.EffectNum, effect.Type, effect.Status, effect.Timer));
        }

        private void HandleMagicData(PacketHeader header, ReadOnlySpan<byte> payload)
        {
            var magic = new S2C_0x0AA_MagicData(payload);
            if (!magic.IsValid) return;

            GordianLog.Info(LogCategories.Combat, "Received 0x0AA Learned Magic Spell List update.");
            _localPlayerState.UpdateFromMagicData(magic);
        }

        private void HandleCommandData(PacketHeader header, ReadOnlySpan<byte> payload)
        {
            var cmd = new S2C_0x0AC_CommandData(payload);
            if (!cmd.IsValid) return;

            GordianLog.Info(LogCategories.Combat, "Received 0x0AC Command Data (Weaponskills, Abilities, Traits) update.");
            _localPlayerState.UpdateFromCommandData(cmd);
        }

        private void HandleAbilRecast(PacketHeader header, ReadOnlySpan<byte> payload)
        {
            var recast = new S2C_0x119_AbilRecast(payload);
            if (!recast.IsValid) return;

            GordianLog.Debug(LogCategories.Combat, $"Received 0x119 Ability Recasts update (MountRecast={recast.MountRecast}s).");
            _localPlayerState.UpdateFromAbilRecast(recast);
            _combatState.UpdateRecasts(recast);
        }

        /// <summary>
        /// S2C 0x0F9: the dead character's menu now offers a Raise or a Tractor (or only the home point again). The
        /// client does not read the packet's UniqueNo (XiPackets), so it is applied whoever it names.
        /// </summary>
        private void HandleRes(PacketHeader header, ReadOnlySpan<byte> payload)
        {
            var res = new S2C_0x0F9_Res(payload);
            if (!res.IsValid) return;

            GordianLog.Info(LogCategories.Combat, $"Death menu 0x0F9: type {res.RawType} ({res.Type}) for 0x{res.UniqueNo:X8}.");
            _localPlayerState.ApplyDeathMenu(res.Type);
        }

        #endregion

        #region Outbound Action Methods

        /// <summary>
        /// Player action requests (C2S 0x01A and the other requests below) ask to leave at once: a cast waited up to a quarter
        /// second for the next 250 ms datagram before the server even saw it (#132 round 2, "casting feels delayed"). The
        /// datagram also carries whatever else is queued. Only PacketFlow's send cycle honours it: at retail's, the default
        /// since #991, retail's own requests ride the next 0.4 s cycle datagram, and so do ours.
        /// </summary>
        internal const bool SendActionsAtOnce = true;

        /// <summary>
        /// Sends a death menu answer (C2S 0x01A <see cref="CliActionId.HomepointMenu"/>, <see cref="CliActionId.RaiseMenu"/>
        /// or <see cref="CliActionId.TractorMenu"/>) for the local player with ActionBuf[0] = <paramref name="statusId"/>.
        /// </summary>
        public async Task RequestDeathMenuAsync(CliActionId action, uint statusId, ushort playerIndex)
        {
            if (action is not (CliActionId.HomepointMenu or CliActionId.RaiseMenu or CliActionId.TractorMenu))
            {
                throw new ArgumentOutOfRangeException(nameof(action), action, "Not a death menu action.");
            }
            byte[] buffer = new byte[CombatPacketBuilder.ActionPacketSize];
            ushort seq = ++_sequenceNumber;
            uint playerId = _localPlayerState.ServerId;
            int length = action switch
            {
                CliActionId.HomepointMenu => CombatPacketBuilder.BuildHomepointMenuRequest(buffer, seq, playerId, playerIndex, (HomepointMenuChoice)statusId),
                CliActionId.RaiseMenu => CombatPacketBuilder.BuildRaiseMenuRequest(buffer, seq, playerId, playerIndex, (ReviveMenuAnswer)statusId),
                _ => CombatPacketBuilder.BuildTractorMenuRequest(buffer, seq, playerId, playerIndex, (ReviveMenuAnswer)statusId),
            };

            LogOutbound(0x01A, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        /// <summary>
        /// Asks to engage a target (0x01A Attack). The engagement is not recorded here: the server may refuse it (#739), and
        /// <c>PlayerActionService</c> engages when the character's S2C 0x037 status turns engaged.
        /// </summary>
        public async Task RequestAttackAsync(uint targetId, ushort targetIndex)
        {
            byte[] buffer = new byte[28];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildAttackRequest(buffer, seq, targetId, targetIndex);

            LogOutbound(0x01A, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        /// <summary>Talks to an NPC or door (0x01A action 0): the server starts its event or prints its line.</summary>
        public async Task RequestTalkAsync(uint targetId, ushort targetIndex)
        {
            byte[] buffer = new byte[28];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildTalkRequest(buffer, seq, targetId, targetIndex);

            LogOutbound(0x01A, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        /// <summary>Examines a target (0x0DD kind 0: the command menu's Check, <c>/check</c>); the server answers with its check message.</summary>
        public async Task RequestCheckAsync(uint targetId, ushort targetIndex)
        {
            byte[] buffer = new byte[16];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildCheckRequest(buffer, seq, targetId, targetIndex);

            LogOutbound(0x0DD, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        public async Task RequestAttackOffAsync(uint targetId, ushort targetIndex)
        {
            byte[] buffer = new byte[28];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildAttackOffRequest(buffer, seq, targetId, targetIndex);

            _combatState.Disengage();
            LogOutbound(0x01A, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        public async Task RequestCastMagicAsync(uint targetId, ushort targetIndex, ushort spellId, Vector3 targetOffset = default)
        {
            byte[] buffer = new byte[28];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildCastMagicRequest(buffer, seq, targetId, targetIndex, spellId, targetOffset);

            _combatState.StartCasting(spellId);
            LogOutbound(0x01A, seq, buffer.AsSpan(4, length - 4));
            // Times the press-to-chant delay against the 0x028 start in the session log (#132 round 2).
            GordianLog.Debug(LogCategories.Combat, $"Sending 0x01A cast: spell {spellId} on {targetId:X8}.");
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        public async Task RequestWeaponskillAsync(uint targetId, ushort targetIndex, ushort wsId)
        {
            byte[] buffer = new byte[28];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildWeaponskillRequest(buffer, seq, targetId, targetIndex, wsId);

            LogOutbound(0x01A, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        public async Task RequestJobAbilityAsync(uint targetId, ushort targetIndex, ushort abilityId)
        {
            byte[] buffer = new byte[28];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildJobAbilityRequest(buffer, seq, targetId, targetIndex, abilityId);

            LogOutbound(0x01A, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        public async Task RequestShootAsync(uint targetId, ushort targetIndex)
        {
            byte[] buffer = new byte[28];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildShootRequest(buffer, seq, targetId, targetIndex);

            LogOutbound(0x01A, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        public async Task RequestAssistAsync(uint targetId, ushort targetIndex)
        {
            byte[] buffer = new byte[28];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildAssistRequest(buffer, seq, targetId, targetIndex);

            LogOutbound(0x01A, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        public async Task RequestMountAsync(uint mountId)
        {
            byte[] buffer = new byte[28];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildMountRequest(buffer, seq, mountId);

            LogOutbound(0x01A, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        public async Task RequestDismountAsync()
        {
            byte[] buffer = new byte[28];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildDismountRequest(buffer, seq);

            LogOutbound(0x01A, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        /// <summary>
        /// Sends a C2S 0x01A action of any kind with ActionBuf[0] = <paramref name="param"/> (see
        /// <see cref="CombatPacketBuilder.BuildAction"/>). <see cref="CliActionId.ChangeTarget"/> does not move the
        /// engagement itself: the server's S2C 0x058 for the new target does (#739), and a refused switch keeps the old one.
        /// </summary>
        public async Task RequestActionAsync(CliActionId action, uint targetId = 0, ushort targetIndex = 0, uint param = 0)
        {
            byte[] buffer = new byte[CombatPacketBuilder.ActionPacketSize];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildAction(buffer, seq, action, targetId, targetIndex, param);

            LogOutbound(0x01A, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        public async Task RequestEmoteAsync(uint targetId, ushort targetIndex, EmoteId emoteId, byte mode = 0, ushort param = 0)
        {
            byte[] buffer = new byte[16];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildEmoteRequest(buffer, seq, targetId, targetIndex, emoteId, mode, param);

            LogOutbound(0x05D, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        public async Task RequestBuffCancelAsync(ushort buffId)
        {
            byte[] buffer = new byte[8];
            ushort seq = ++_sequenceNumber;
            int length = CombatPacketBuilder.BuildBuffCancelRequest(buffer, seq, buffId);

            LogOutbound(0x0F1, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        /// <summary>
        /// Sends C2S 0x11D (<c>/jump</c>). LandSandBoat drops it unless <paramref name="playerIndex"/> is the character's own
        /// target index (it validates both the id and the index, <c>c2s/0x11d_jump.cpp</c>), then relays S2C 0x11E to others.
        /// </summary>
        public async Task RequestJumpAsync(ushort playerIndex = 0)
        {
            byte[] buffer = new byte[12];
            ushort seq = ++_sequenceNumber;
            uint playerId = _localPlayerState.ServerId;
            int length = CombatPacketBuilder.BuildJumpRequest(buffer, seq, playerId, playerIndex);

            LogOutbound(0x11D, seq, buffer.AsSpan(4, length - 4));
            await _sendChunkCallback(buffer.AsMemory(0, length), SendActionsAtOnce).ConfigureAwait(false);
        }

        private void LogOutbound(ushort packetId, ushort sequenceId, ReadOnlySpan<byte> payload)
        {
            if (LogOutboundOnRoute)
            {
                _logPacketCallback?.Invoke(PacketDirection.Outbound, packetId, sequenceId, payload);
            }
        }

        #endregion
    }
}
