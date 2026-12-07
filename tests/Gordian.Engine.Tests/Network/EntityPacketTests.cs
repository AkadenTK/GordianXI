// tests/Gordian.Engine.Tests/Network/EntityPacketTests.cs
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Gordian.Core.Network.Packets;
using Gordian.Engine.Ui;
using Gordian.Core.World;
using Xunit;

namespace Gordian.Engine.Tests.Network
{
    public class EntityPacketTests
    {
        [Fact]
        public void S2C_0x00D_CharPc_DecodesValidPayload()
        {
            byte[] payload = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x01020304);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 0x0123);
            payload[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.General | EntityUpdateFlags.Model | EntityUpdateFlags.Name);
            payload[7] = 128; // dir
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8, 4), 10.5f);  // X
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(12, 4), 20.5f); // Y (Elevation)
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(16, 4), 30.5f); // Z (North/South)
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20, 4), 9);     // Flags0: MovTime = 9 (active locomotion)
            payload[24] = 50;  // Speed
            payload[25] = 50;  // SpeedBase
            payload[26] = 95;  // Hpp
            payload[27] = 1;   // ServerStatus

            // Flags1: SeekingParty (bit 11), Anon (bit 12), Away (bit 14), Linkshell (bit 17), GM Lv 3 (bits 24..26)
            uint flags1 = (1 << 11) | (1 << 12) | (1 << 14) | (1 << 17) | (3 << 24);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(28, 4), flags1);

            // Flags2: LS colors R=128, G=64, B=32, Charmed (bit 27)
            uint flags2 = 128 | (64 << 8) | (32 << 16) | (1 << 27);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(32, 4), flags2);

            // Flags3: Trust (bit 0), Mentor (bit 24), NewPlayer (bit 23)
            uint flags3 = 1 | (1 << 23) | (1 << 24);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(36, 4), flags3);

            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(40, 4), 0xDEADBEEF); // BtTargetId
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(44, 2), 42); // CostumeId
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(56, 2), 0x0567); // PetActorIndex

            // GrapIDTbl at 0x44 (72 bytes - 4 header = 68 in payload)
            for (int i = 0; i < 9; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x44 + (i * 2), 2), (ushort)(0x1000 + i));
            }

            // Name at 0x56 (0x5A - 4 = 0x56)
            byte[] nameBytes = Encoding.ASCII.GetBytes("TestPlayer");
            nameBytes.CopyTo(payload.AsSpan(0x56));

            var pc = new S2C_0x00D_CharPc(payload);

            Assert.True(pc.IsValid);
            Assert.False(pc.IsDespawn);
            Assert.True(pc.HasPosition);
            Assert.True(pc.HasModel);
            Assert.True(pc.HasName);

            Assert.Equal(0x01020304u, pc.UniqueNo);
            Assert.Equal(0x0123, pc.ActorIndex);
            Assert.Equal(128, pc.Direction);
            Assert.Equal(10.5f, pc.X);
            Assert.Equal(20.5f, pc.Y);
            Assert.Equal(30.5f, pc.Z);
            Assert.Equal(50, pc.Speed);
            Assert.Equal(9, pc.MovTime);
            Assert.True(pc.IsMoving);
            Assert.Equal(95, pc.Hpp);
            Assert.Equal(0xDEADBEEFu, pc.BtTargetId);
            Assert.Equal(42, pc.CostumeId);
            Assert.Equal(0x0567, pc.PetActorIndex);

            Assert.True(pc.IsSeekingParty);
            Assert.True(pc.IsAnonymous);
            Assert.True(pc.IsAway);
            Assert.True(pc.HasLinkshell);
            Assert.Equal(3, pc.GmLevel);

            Assert.Equal(128, pc.LsColorR);
            Assert.Equal(64, pc.LsColorG);
            Assert.Equal(32, pc.LsColorB);
            Assert.True(pc.IsCharmed);

            Assert.True(pc.IsTrust);
            Assert.True(pc.IsMentor);
            Assert.True(pc.IsNewPlayer);

            Span<ushort> grap = stackalloc ushort[9];
            Assert.True(pc.TryGetGrapIdTable(grap));
            Assert.Equal(0x1000, grap[0]);
            Assert.Equal(0x1008, grap[8]);

            Assert.Equal("TestPlayer", pc.GetName());
        }

        [Fact]
        public void S2C_0x00D_CharPc_HandlesDespawnAndInvalidPayload()
        {
            byte[] despawnPayload = new byte[0x30];
            BinaryPrimitives.WriteUInt32LittleEndian(despawnPayload.AsSpan(0, 4), 0x55);
            BinaryPrimitives.WriteUInt16LittleEndian(despawnPayload.AsSpan(4, 2), 0x10);
            despawnPayload[6] = (byte)EntityUpdateFlags.Despawn;

            var pcDespawn = new S2C_0x00D_CharPc(despawnPayload);
            Assert.True(pcDespawn.IsValid);
            Assert.True(pcDespawn.IsDespawn);

            byte[] shortPayload = new byte[10];
            var pcInvalid = new S2C_0x00D_CharPc(shortPayload);
            Assert.False(pcInvalid.IsValid);
        }

        [Fact]
        public void S2C_0x00E_CharNpc_DecodesValidPayload()
        {
            byte[] payload = new byte[0x50];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x20000001);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 25);
            payload[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.Name);
            payload[7] = 64;
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8, 4), 100.0f);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(12, 4), 200.0f); // Y (Elevation)
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(16, 4), 300.0f); // Z (North/South)
            payload[24] = 40; // Speed
            payload[26] = 100; // Hpp
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(40, 4), 0x11223344); // ClaimId
            payload[44] = (byte)EntitySubKind.Elevator;

            // Name at 0x30 (0x34 - 4 = 0x30)
            Encoding.ASCII.GetBytes("Elevator_A").CopyTo(payload.AsSpan(0x30));

            var npc = new S2C_0x00E_CharNpc(payload);
            Assert.True(npc.IsValid);
            Assert.False(npc.IsDespawn);
            Assert.True(npc.HasPosition);
            Assert.True(npc.HasName);

            Assert.Equal(0x20000001u, npc.UniqueNo);
            Assert.Equal(25, npc.ActorIndex);
            Assert.Equal(64, npc.Direction);
            Assert.Equal(100.0f, npc.X);
            Assert.Equal(200.0f, npc.Y);
            Assert.Equal(300.0f, npc.Z);
            Assert.Equal(40, npc.Speed);
            Assert.Equal(100, npc.Hpp);
            Assert.Equal(0x11223344u, npc.ClaimId);
            Assert.Equal(EntitySubKind.Elevator, npc.SubKind);
            Assert.Equal("Elevator_A", npc.GetName());
        }

        [Fact]
        public void S2C_0x037_CharStatus_DecodesValidPayload()
        {
            byte[] payload = new byte[0x60];
            payload[0] = 1; // Buff icon 1
            payload[1] = 2; // Buff icon 2
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(32, 4), 0x7777); // UniqueNo
            // Flags0: HPP at bits 16..23
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(36, 4), 85 << 16);
            // Flags1: Speed at bits 0..11
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(40, 4), 50);
            payload[45] = 10; // R
            payload[46] = 20; // G
            payload[47] = 30; // B
            // Flags2: PetIndex at bits 3..18
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(48, 4), 77 << 3);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(56, 4), 60 * (360 + 1800)); // Dead counter: 1/60 s ticks, +6 min
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(64, 2), 5); // CostumeId
            payload[0x57] = 2; // MountId
            payload[0x58] = 0x7B; // WardrobeMask

            var status = new S2C_0x037_CharStatus(payload);
            Assert.True(status.IsValid);
            Assert.Equal(0x7777u, status.UniqueNo);
            Assert.Equal(85, status.Hpp);
            Assert.Equal(50, status.Speed);
            Assert.Equal(10, status.LsColorR);
            Assert.Equal(20, status.LsColorG);
            Assert.Equal(30, status.LsColorB);
            Assert.Equal(77, status.PetActorIndex);
            Assert.Equal(60u * (360 + 1800), status.DeadCounterTicks);
            Assert.Equal(1800u, status.HomepointSecondsRemaining);
            Assert.Equal(0u, S2C_0x037_CharStatus.DeadCounterToSeconds(60 * 300)); // below the 6-minute offset
            Assert.Equal(5, status.CostumeId);
            Assert.Equal(2, status.MountId);
            Assert.Equal(0x7B, status.WardrobeMask);
            Assert.Equal(1, status.BuffStatus[0]);
            Assert.Equal(2, status.BuffStatus[1]);
        }

        [Fact]
        public void S2C_0x061_CliStatus_DecodesValidPayload()
        {
            byte[] payload = new byte[0x6C];
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0, 4), 1450); // HP
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(4, 4), 620);  // MP
            payload[8] = (byte)JobId.Warrior;
            payload[9] = 99;
            payload[10] = (byte)JobId.Ninja;
            payload[11] = 49;
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(12, 2), 4500); // ExpNow
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(14, 2), 40000); // ExpNext: above short.MaxValue, as LSB sends

            // bp_base at 16..29: STR, DEX, VIT, AGI, INT, MND, CHR
            for (int i = 0; i < 7; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(16 + (i * 2), 2), (ushort)(70 + i));
            }

            // bp_adj at 30..43
            for (int i = 0; i < 7; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(30 + (i * 2), 2), (short)(10 + i));
            }

            BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(44, 2), 520); // Attack
            BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(46, 2), 480); // Defense

            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(64, 2), 101); // Title
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(66, 2), 10);  // Rank
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(70, 2), 245); // HomePointZone
            payload[76] = 2; // Nation
            payload[78] = 5; // SuperiorLevel
            payload[81] = 119; // ItemLevel

            var stats = new S2C_0x061_CliStatus(payload);
            Assert.True(stats.IsValid);
            Assert.Equal(1450, stats.HpMax);
            Assert.Equal(620, stats.MpMax);
            Assert.Equal(JobId.Warrior, stats.MainJob);
            Assert.Equal(99, stats.MainJobLevel);
            Assert.Equal(JobId.Ninja, stats.SubJob);
            Assert.Equal(49, stats.SubJobLevel);
            Assert.Equal(4500, stats.ExpNow);
            Assert.Equal(40000, stats.ExpNext);
            Assert.Equal(520, stats.Attack);
            Assert.Equal(480, stats.Defense);
            Assert.Equal(70, stats.GetBaseStat(0));
            Assert.Equal(10, stats.GetStatModifier(0));
            Assert.Equal(101, stats.TitleId);
            Assert.Equal(10, stats.Rank);
            Assert.Equal(245, stats.HomePointZone);
            Assert.Equal(2, stats.Nation);
            Assert.Equal(5, stats.SuperiorLevel);
            Assert.Equal(119, stats.ItemLevel);
        }

        [Fact]
        public void S2C_0x062_CliStatus2_DecodesValidPayload()
        {
            byte[] payload = new byte[252];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 45); // Recast 0
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4, 4), 90); // Recast 1

            // Skill 0: Sword skill 424 | 0x8000 (capped)
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(124, 2), 424 | 0x8000);
            // Skill 1: Shield skill 350 (uncapped)
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(126, 2), 350);

            var skills = new S2C_0x062_CliStatus2(payload);
            Assert.True(skills.IsValid);
            Assert.Equal(45u, skills.GetCommandRecast(0));
            Assert.Equal(90u, skills.GetCommandRecast(1));
            Assert.Equal(424, skills.GetSkillLevel(0));
            Assert.True(skills.IsSkillCapped(0));
            Assert.Equal(350, skills.GetSkillLevel(1));
            Assert.False(skills.IsSkillCapped(1));
        }

        [Fact]
        public void S2C_0x062_CliStatus2_DecodesCraftSkillsAsLevelAndRank()
        {
            byte[] payload = new byte[252];
            // Skill 48 (Fishing): level 62, rank 6 (Craftsman), rank cap not reached
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(124 + (48 * 2), 2), (62 * 0x20) + 6);
            // Skill 49 (Woodworking): level 70, rank 7, at its rank cap
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(124 + (49 * 2), 2), ((70 * 0x20) + 7) | 0x8000);
            // Skill 58: unused, sent as 0xFFFF
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(124 + (58 * 2), 2), 0xFFFF);

            var skills = new S2C_0x062_CliStatus2(payload);
            Assert.Equal(62, skills.GetSkillLevel(48));
            Assert.Equal(6, skills.GetCraftRank(48));
            Assert.False(skills.IsSkillCapped(48));
            Assert.Equal(70, skills.GetSkillLevel(49));
            Assert.Equal(7, skills.GetCraftRank(49));
            Assert.True(skills.IsSkillCapped(49));
            Assert.Equal(0, skills.GetSkillLevel(58));
            Assert.Equal(0, skills.GetCraftRank(58));
            Assert.False(skills.IsSkillCapped(58));
        }

        [Fact]
        public void S2C_0x076_GroupEffects_DecodesPartyBuffs()
        {
            byte[] payload = new byte[S2C_0x076_GroupEffects.MemberEntrySize * 2];
            // Member 0
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x101);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 1);
            payload[16] = 5; // Buff 0
            // Member 1
            int m1Offset = S2C_0x076_GroupEffects.MemberEntrySize;
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(m1Offset, 4), 0x102);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(m1Offset + 4, 2), 2);
            payload[m1Offset + 16] = 9; // Buff 0

            var effects = new S2C_0x076_GroupEffects(payload);
            Assert.True(effects.IsValid);
            Assert.Equal(2, effects.MemberCount);
            Assert.Equal(0x101u, effects.GetMemberUniqueNo(0));
            Assert.Equal(1, effects.GetMemberActorIndex(0));
            Assert.Equal(5, effects.GetMemberBuffs(0)[0]);
            Assert.Equal(0x102u, effects.GetMemberUniqueNo(1));
            Assert.Equal(2, effects.GetMemberActorIndex(1));
            Assert.Equal(9, effects.GetMemberBuffs(1)[0]);
        }

        [Fact]
        public void S2C_0x077_EntityVis_DecodesVisibilityList()
        {
            byte[] payload = new byte[4 + (4 * 3)];
            payload[0] = 1; // Flags
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4, 4), 0x501);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8, 4), 0x502);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(12, 4), 0x503);

            var vis = new S2C_0x077_EntityVis(payload);
            Assert.True(vis.IsValid);
            Assert.Equal(1, vis.Flags);
            Assert.Equal(3, vis.Count);
            Assert.Equal(0x501u, vis.GetUniqueNo(0));
            Assert.Equal(0x502u, vis.GetUniqueNo(1));
            Assert.Equal(0x503u, vis.GetUniqueNo(2));

            // Any other flag value: the data is not a UniqueNo list.
            payload[0] = 2;
            var other = new S2C_0x077_EntityVis(payload);
            Assert.True(other.IsValid);
            Assert.False(other.IsUniqueNoList);
            Assert.Equal(0, other.Count);
            Assert.Equal(0u, other.GetUniqueNo(0));
        }

        [Fact]
        public void OutboundBuilders_BuildValidPackets()
        {
            // 1. ClStat (0x00F)
            byte[] clStat = EntityOutboundPackets.BuildClStat(new uint[] { 1, 2, 3 }, sequenceId: 0x11);
            Assert.Equal(EntityOutboundPackets.ClStatSubPacketSize, clStat.Length);
            ushort headerWord = BinaryPrimitives.ReadUInt16LittleEndian(clStat.AsSpan(0, 2));
            Assert.Equal(0x00F, headerWord & 0x1FF);
            Assert.Equal(9, headerWord >> 9);
            Assert.Equal(0x11, BinaryPrimitives.ReadUInt16LittleEndian(clStat.AsSpan(2, 2)));
            Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(clStat.AsSpan(4, 4)));

            // 2. CharReq (0x016)
            byte[] charReq = EntityOutboundPackets.BuildCharReq(actIndex: 250, sequenceId: 0x22);
            Assert.Equal(EntityOutboundPackets.CharReqSubPacketSize, charReq.Length);
            headerWord = BinaryPrimitives.ReadUInt16LittleEndian(charReq.AsSpan(0, 2));
            Assert.Equal(0x016, headerWord & 0x1FF);
            Assert.Equal(2, headerWord >> 9);
            Assert.Equal(0x22, BinaryPrimitives.ReadUInt16LittleEndian(charReq.AsSpan(2, 2)));
            Assert.Equal(250, BinaryPrimitives.ReadUInt16LittleEndian(charReq.AsSpan(4, 2)));

            // 3. CharReq2 (0x017)
            byte[] charReq2 = EntityOutboundPackets.BuildCharReq2(actIndex: 300, uniqueNo2: 0xABC, uniqueNo3: 0xDEF, flg: 1, flg2: 2, sequenceId: 0x33);
            Assert.Equal(EntityOutboundPackets.CharReq2SubPacketSize, charReq2.Length);
            headerWord = BinaryPrimitives.ReadUInt16LittleEndian(charReq2.AsSpan(0, 2));
            Assert.Equal(0x017, headerWord & 0x1FF);
            Assert.Equal(5, headerWord >> 9);
            Assert.Equal(0x33, BinaryPrimitives.ReadUInt16LittleEndian(charReq2.AsSpan(2, 2)));
            Assert.Equal(300, BinaryPrimitives.ReadUInt16LittleEndian(charReq2.AsSpan(4, 2)));
            Assert.Equal(0xABCu, BinaryPrimitives.ReadUInt32LittleEndian(charReq2.AsSpan(8, 4)));
            Assert.Equal(0xDEFu, BinaryPrimitives.ReadUInt32LittleEndian(charReq2.AsSpan(12, 4)));

            // 4. CliStatus (0x061)
            byte[] cliStatus = EntityOutboundPackets.BuildCliStatus(unknown00: 0, sequenceId: 0x44);
            Assert.Equal(EntityOutboundPackets.CliStatusSubPacketSize, cliStatus.Length);
            headerWord = BinaryPrimitives.ReadUInt16LittleEndian(cliStatus.AsSpan(0, 2));
            Assert.Equal(0x061, headerWord & 0x1FF);
            Assert.Equal(2, headerWord >> 9);
            Assert.Equal(0x44, BinaryPrimitives.ReadUInt16LittleEndian(cliStatus.AsSpan(2, 2)));
            Assert.Equal(0, cliStatus[4]);
        }

        [Fact]
        public void S2C_0x01B_JobInfo_DecodesValidPayload()
        {
            byte[] payload = new byte[128];
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2, 2), 0x0101); // FaceNo / race
            payload[4] = (byte)JobId.Paladin; // MainJob (PLD = 7)
            payload[5] = 1; // HairNo
            payload[6] = 2; // Size
            payload[7] = (byte)JobId.Warrior; // SubJob (WAR = 1)
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8, 4), 0xFFFF); // GetJobFlag

            // job_lev (offset 12..27)
            payload[12 + (int)JobId.Paladin] = 75;
            payload[12 + (int)JobId.Warrior] = 37;

            // bp_base at 28..41
            for (int i = 0; i < 7; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(28 + (i * 2), 2), (ushort)(60 + i));
            }

            // bp_adj at 42..55
            for (int i = 0; i < 7; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(42 + (i * 2), 2), (short)(5 + i));
            }

            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(56, 4), 1250); // HpMax
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(60, 4), 450);  // MpMax
            payload[64] = 1; // SubJobUnlockedFlag

            // job_lev2 at 68..91
            payload[68 + (int)JobId.Paladin] = 75;
            payload[68 + (int)JobId.Warrior] = 37;

            var jobInfo = new S2C_0x01B_JobInfo(payload);
            Assert.True(jobInfo.IsValid);
            Assert.Equal(JobId.Paladin, jobInfo.MainJob);
            Assert.Equal(75, jobInfo.MainJobLevel);
            Assert.Equal(JobId.Warrior, jobInfo.SubJob);
            Assert.Equal(37, jobInfo.SubJobLevel);
            Assert.Equal(1250, jobInfo.HpMax);
            Assert.Equal(450, jobInfo.MpMax);
            Assert.Equal(60, jobInfo.GetBaseStat(0));
            Assert.Equal(5, jobInfo.GetStatModifier(0));
            Assert.Equal(75, jobInfo.GetJobLevel(JobId.Paladin));
            Assert.Equal(37, jobInfo.GetJobLevel(JobId.Warrior));
        }

        [Fact]
        public void S2C_0x0DF_GroupAttr_DecodesValidPayload()
        {
            byte[] payload = new byte[36];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x12345678); // UniqueNo
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4, 4), 980);         // Hp
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8, 4), 320);         // Mp
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(12, 4), 1500);       // Tp
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(16, 2), 0x400);      // ActIndex
            payload[18] = 88; // Hpp
            payload[19] = 71; // Mpp
            payload[20] = 0;  // Kind
            payload[21] = 0;  // MoghouseFlag
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(22, 2), 101); // ZoneNo
            payload[28] = (byte)JobId.WhiteMage; // MainJob (WHM = 3)
            payload[29] = 75;                    // MainJobLevel
            payload[30] = (byte)JobId.BlackMage; // SubJob (BLM = 4)
            payload[31] = 37;                    // SubJobLevel

            var groupAttr = new S2C_0x0DF_GroupAttr(payload);
            Assert.True(groupAttr.IsValid);
            Assert.Equal(0x12345678u, groupAttr.UniqueNo);
            Assert.Equal(980u, groupAttr.Hp);
            Assert.Equal(320u, groupAttr.Mp);
            Assert.Equal(1500u, groupAttr.Tp);
            Assert.Equal(0x400, groupAttr.ActorIndex);
            Assert.Equal(88, groupAttr.Hpp);
            Assert.Equal(71, groupAttr.Mpp);
            Assert.Equal(JobId.WhiteMage, groupAttr.MainJob);
            Assert.Equal(75, groupAttr.MainJobLevel);
            Assert.Equal(JobId.BlackMage, groupAttr.SubJob);
            Assert.Equal(37, groupAttr.SubJobLevel);
        }

        [Fact]
        public void LocalPlayerState_UpdateFromJobInfo_PopulatesJobsAndStats()
        {
            var state = new Gordian.Core.World.LocalPlayerState();
            byte[] payload = new byte[128];
            payload[4] = (byte)JobId.RedMage;
            payload[7] = (byte)JobId.BlackMage;
            payload[68 + (int)JobId.RedMage] = 75;
            payload[68 + (int)JobId.BlackMage] = 37;
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(56, 4), 1000);
            BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(60, 4), 600);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(28, 2), 65); // STR

            bool vitalsFired = false;
            bool statsFired = false;
            state.VitalsUpdated += () => vitalsFired = true;
            state.StatsUpdated += () => statsFired = true;

            var jobInfo = new S2C_0x01B_JobInfo(payload);
            state.UpdateFromJobInfo(jobInfo);

            Assert.True(vitalsFired);
            Assert.True(statsFired);
            Assert.Equal(JobId.RedMage, state.MainJob);
            Assert.Equal(75, state.MainJobLevel);
            Assert.Equal(JobId.BlackMage, state.SubJob);
            Assert.Equal(37, state.SubJobLevel);
            Assert.Equal(1000, state.MaxHp);
            Assert.Equal(600, state.MaxMp);
            Assert.Equal(65, state.BaseStats[0]);
            // Every job's level is kept for the Status window's Job Levels (#23); jobs at 0 stay 0.
            Assert.Equal(75, state.JobLevels[(int)JobId.RedMage]);
            Assert.Equal(37, state.JobLevels[(int)JobId.BlackMage]);
            Assert.Equal(0, state.JobLevels[(int)JobId.Warrior]);
        }

        [Fact]
        public void LocalPlayerState_UpdateFromGroupAttr_PopulatesVitals()
        {
            var state = new Gordian.Core.World.LocalPlayerState();
            byte[] payload = new byte[36];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(4, 4), 850);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8, 4), 300);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(12, 4), 2200);
            payload[18] = 85; // HPP
            payload[28] = (byte)JobId.Thief;
            payload[29] = 99;
            payload[30] = (byte)JobId.Ninja;
            payload[31] = 49;

            var groupAttr = new S2C_0x0DF_GroupAttr(payload);
            state.UpdateFromGroupAttr(groupAttr);

            Assert.Equal(850, state.CurrentHp);
            Assert.Equal(300, state.CurrentMp);
            Assert.Equal(2200, state.CurrentTp);
            Assert.Equal(85, state.Hpp);
            Assert.Equal(JobId.Thief, state.MainJob);
            Assert.Equal(99, state.MainJobLevel);
            Assert.Equal(JobId.Ninja, state.SubJob);
            Assert.Equal(49, state.SubJobLevel);
        }

        [Fact]
        public void LocalPlayerState_FallbackHpEstimation_CalculatesFromMaxHpAndHpp()
        {
            var state = new Gordian.Core.World.LocalPlayerState();

            // Set HPP to 88% via CharStatus
            byte[] charStatusPayload = new byte[96];
            BinaryPrimitives.WriteUInt32LittleEndian(charStatusPayload.AsSpan(36, 4), 88u << 16); // Flags0: HPP at bits 16..23
            var charStatus = new S2C_0x037_CharStatus(charStatusPayload);
            state.UpdateFromCharStatus(charStatus);

            Assert.Equal(88, state.Hpp);
            Assert.Equal(0, state.CurrentHp); // MaxHp not yet known

            // Now receive 0x01B with MaxHp = 1000
            byte[] jobInfoPayload = new byte[128];
            BinaryPrimitives.WriteInt32LittleEndian(jobInfoPayload.AsSpan(56, 4), 1000);
            var jobInfo = new S2C_0x01B_JobInfo(jobInfoPayload);
            state.UpdateFromJobInfo(jobInfo);

            // Fallback estimation should set CurrentHp = 1000 * 88 / 100 = 880
            Assert.Equal(880, state.CurrentHp);
            Assert.Equal(1000, state.MaxHp);
        }

        [Fact]
        public void Costume_OfOtherPlayers_ComesFrom0x00D_AndTheLocalPlayers_From0x037()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState { ServerId = 0x01020304 };
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, localPlayer, (chunk, enc) => Task.CompletedTask).Register(dispatcher);

            // Another player's costume rides in the 0x00D (CostumeId at payload +44).
            byte[] pc = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(pc.AsSpan(0, 4), 0x0A0B0C0D);
            BinaryPrimitives.WriteUInt16LittleEndian(pc.AsSpan(4, 2), 0x0200);
            pc[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.General);
            BinaryPrimitives.WriteUInt16LittleEndian(pc.AsSpan(44, 2), 3000);
            dispatcher.Dispatch(new PacketHeader(0x00D, (ushort)(pc.Length + 4), 1), pc);
            Assert.True(world.TryGetByServerId(0x0A0B0C0D, out var other));
            Assert.Equal(3000u, other!.Appearance.ModelId);
            BinaryPrimitives.WriteUInt16LittleEndian(pc.AsSpan(44, 2), 0);
            dispatcher.Dispatch(new PacketHeader(0x00D, (ushort)(pc.Length + 4), 2), pc);
            Assert.Equal(0u, other.Appearance.ModelId);

            // The local player is never sent a 0x00D of their own: the costume is in the 0x037 (CostumeId at payload +64).
            var self = new PlayerEntity(0x01020304, 10);
            world.UpsertEntity(self);
            byte[] status = new byte[0x60];
            BinaryPrimitives.WriteUInt16LittleEndian(status.AsSpan(64, 2), 3000);
            dispatcher.Dispatch(new PacketHeader(0x037, (ushort)(status.Length + 4), 3), status);
            Assert.Equal(3000u, self.Appearance.ModelId);
            BinaryPrimitives.WriteUInt16LittleEndian(status.AsSpan(64, 2), 0);
            dispatcher.Dispatch(new PacketHeader(0x037, (ushort)(status.Length + 4), 4), status);
            Assert.Equal(0u, self.Appearance.ModelId);
        }

        [Fact]
        public void EntityPacketModule_NamelessPc_TriggersCharReqPacket()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState();
            var sentPackets = new List<byte[]>();
            var dispatcher = new PacketDispatcher();

            var module = new EntityPacketModule(world, localPlayer, (chunk, enc) =>
            {
                sentPackets.Add(chunk.ToArray());
                return Task.CompletedTask;
            });
            module.Register(dispatcher);

            // PC update (0x00D) without Name flag (only Position and General)
            byte[] payload = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x01020304);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 0x0123);
            payload[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.General);
            payload[26] = 100; // Hpp

            dispatcher.Dispatch(new PacketHeader(0x00D, (ushort)(payload.Length + 4), 1), payload);

            // Verify an outbound C2S 0x016 (CharReq) was triggered for ActIndex 0x0123
            Assert.NotEmpty(sentPackets);
            var charReq = sentPackets[0];
            ushort packetId = (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(charReq.AsSpan(0, 2)) & 0x1FF);
            Assert.Equal(0x016, packetId);
            ushort requestedIndex = BinaryPrimitives.ReadUInt16LittleEndian(charReq.AsSpan(4, 2));
            Assert.Equal(0x0123, requestedIndex);
        }

        [Fact]
        public void EntityPacketModule_DeltaPositionUpdate_PreservesCachedHpp()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState();
            var dispatcher = new PacketDispatcher();
            var module = new EntityPacketModule(world, localPlayer, (chunk, enc) => Task.CompletedTask);
            module.Register(dispatcher);

            // 1. Initial PC update with General flag and HPP = 85
            byte[] p1 = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(p1.AsSpan(0, 4), 0x01020304);
            BinaryPrimitives.WriteUInt16LittleEndian(p1.AsSpan(4, 2), 0x0123);
            p1[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.General);
            p1[26] = 85; // Hpp
            dispatcher.Dispatch(new PacketHeader(0x00D, (ushort)(p1.Length + 4), 1), p1);

            Assert.True(world.TryGetByServerId(0x01020304, out var ent));
            Assert.Equal(85, ent!.Hpp);

            // 2. Subsequent position delta update where General flag is 0 and HPP is 0
            byte[] p2 = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(p2.AsSpan(0, 4), 0x01020304);
            BinaryPrimitives.WriteUInt16LittleEndian(p2.AsSpan(4, 2), 0x0123);
            p2[6] = (byte)EntityUpdateFlags.Position; // Position only
            p2[26] = 0; // Hpp is 0 on position deltas
            dispatcher.Dispatch(new PacketHeader(0x00D, (ushort)(p2.Length + 4), 2), p2);

            // Entity Hpp should still be 85!
            Assert.Equal(85, ent.Hpp);
        }

        [Fact]
        public void EntityPacketModule_PositionOnlyUpdate_KeepsNamePlateFlagsAndLinkshellColour()
        {
            var world = new WorldState();
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, new LocalPlayerState(), (chunk, enc) => Task.CompletedTask).Register(dispatcher);

            byte[] p1 = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(p1.AsSpan(0, 4), 0x01020304);
            BinaryPrimitives.WriteUInt16LittleEndian(p1.AsSpan(4, 2), 0x0123);
            p1[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.General);
            BinaryPrimitives.WriteUInt32LittleEndian(p1.AsSpan(28, 4), 1u << 17); // LinkShellFlag
            p1[32] = 0x8F; p1[33] = 0xDF; p1[34] = 0xCF;                          // r, g, b
            dispatcher.Dispatch(new PacketHeader(0x00D, (ushort)(p1.Length + 4), 1), p1);

            // A running player's position updates carry no flags or colour.
            byte[] p2 = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(p2.AsSpan(0, 4), 0x01020304);
            BinaryPrimitives.WriteUInt16LittleEndian(p2.AsSpan(4, 2), 0x0123);
            p2[6] = (byte)EntityUpdateFlags.Position;
            dispatcher.Dispatch(new PacketHeader(0x00D, (ushort)(p2.Length + 4), 2), p2);

            Assert.True(world.TryGetByServerId(0x01020304, out var ent));
            var player = Assert.IsType<PlayerEntity>(ent);
            Assert.Equal(NamePlateFlags.Linkshell, player.NamePlate);
            Assert.Equal((0x8F, 0xDF, 0xCF), (player.LsColorR, player.LsColorG, player.LsColorB));
        }

        [Fact]
        public void EntityPacketModule_OtherPlayersLinkDeadFlag_ShowsTheRedCircleUntilCleared()
        {
            // LandSandBoat sets isLinkDead and resends the player with UPDATE_HP (= the General bit) when the player goes
            // link dead, and again when traffic resumes (map_session_container.cpp; #235).
            var world = new WorldState();
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, new LocalPlayerState(), (chunk, enc) => Task.CompletedTask).Register(dispatcher);

            byte[] p = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(0, 4), 0x01020304);
            BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(4, 2), 0x0123);
            p[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.General);
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(28, 4), (1u << 17) | (1u << 18)); // LinkShellFlag | LinkDeadFlag
            dispatcher.Dispatch(new PacketHeader(0x00D, (ushort)(p.Length + 4), 1), p);

            Assert.True(world.TryGetByServerId(0x01020304, out var ent));
            var player = Assert.IsType<PlayerEntity>(ent);
            Assert.Equal(NamePlateIcon.LinkDead, NamePlateStyle.Icon(player.NamePlate, player.GmLevel));

            p[6] = (byte)EntityUpdateFlags.General;
            BinaryPrimitives.WriteUInt32LittleEndian(p.AsSpan(28, 4), 1u << 17); // back: LinkShellFlag only
            dispatcher.Dispatch(new PacketHeader(0x00D, (ushort)(p.Length + 4), 2), p);
            Assert.Equal(NamePlateIcon.Linkshell, NamePlateStyle.Icon(player.NamePlate, player.GmLevel));
        }

        [Fact]
        public void EntityPacketModule_RateLimitsCharReq()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState();
            var sentPackets = new List<byte[]>();
            var dispatcher = new PacketDispatcher();
            var module = new EntityPacketModule(world, localPlayer, (chunk, enc) =>
            {
                sentPackets.Add(chunk.ToArray());
                return Task.CompletedTask;
            });
            module.Register(dispatcher);

            byte[] payload = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x01020304);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 0x0123);
            payload[6] = (byte)EntityUpdateFlags.Position;

            // Dispatch twice immediately
            dispatcher.Dispatch(new PacketHeader(0x00D, (ushort)(payload.Length + 4), 1), payload);
            dispatcher.Dispatch(new PacketHeader(0x00D, (ushort)(payload.Length + 4), 2), payload);

            // Only 1 CharReq packet should have been sent due to rate-limiting
            Assert.Single(sentPackets);
        }

        [Fact]
        public void S2C_0x00E_CharNpc_DecodesEquippedLook()
        {
            // 0x48 byte packet => 0x44 byte payload
            byte[] payload = new byte[0x44];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x01000002);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 42); // ActorIndex
            payload[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.Name | EntityUpdateFlags.Model);

            // look_t at offset 0x2C:
            // 0x2C: size = 1 (MODEL_EQUIPPED)
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2C, 2), 1);
            // 0x2E: face = 2
            payload[0x2E] = 2;
            // 0x2F: race = 3 (ElvaanMale)
            payload[0x2F] = 3;
            // 0x30..0x3F: head, body, hands, legs, feet, main, sub, ranged
            ushort[] expectedSlots = { 101, 202, 303, 404, 505, 606, 707, 808 };
            for (int i = 0; i < 8; i++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x30 + (i * 2), 2), expectedSlots[i]);
            }

            var npc = new S2C_0x00E_CharNpc(payload);
            Assert.True(npc.IsValid);
            Assert.Equal(1, npc.LookSize);
            Assert.True(npc.IsEquippedLook);
            Assert.Equal(0u, npc.GetModelId());

            Assert.True(npc.TryGetEquippedLook(out byte race, out byte face, out ushort[] grapTable));
            Assert.Equal(3, race);
            Assert.Equal(2, face);
            Assert.Equal(9, grapTable.Length);
            Assert.Equal((3 << 8) | 2, grapTable[0]); // FaceModel
            for (int i = 0; i < 8; i++)
            {
                Assert.Equal(expectedSlots[i], grapTable[i + 1]);
            }
        }

        /// <summary>
        /// Yatniel (#426): LandSandBoat's look <c>0x01000F0000101120113011401150006000700000</c> has race 0; the retail client
        /// draws a Hume male, so the gear look is read as race 1.
        /// </summary>
        [Fact]
        public void S2C_0x00E_CharNpc_GearLookWithRaceZero_IsAHumeMale()
        {
            byte[] payload = new byte[0x44];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x010F5042);
            payload[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.Model);
            Convert.FromHexString("01000F0000101120113011401150006000700000").CopyTo(payload.AsSpan(0x2C));

            var npc = new S2C_0x00E_CharNpc(payload);
            Assert.True(npc.TryGetEquippedLook(out byte race, out byte face, out ushort[] grapTable));
            Assert.Equal(S2C_0x00E_CharNpc.GearLookDefaultRace, race);
            Assert.Equal(15, face);
            Assert.Equal((1 << 8) | 15, grapTable[0]);
            Assert.Equal(0x2011, grapTable[2]);
        }

        /// <summary>
        /// A chocobo (#716): Bastok Markets [S] 0x010571DC as the retail client received it from LandSandBoat (2026-11-30),
        /// SubKind 7 with <c>GrapIDTbl</c> 34, 0, 0, 0, 1: race 34 (blue), legs 1 (the barding), no face.
        /// </summary>
        [Fact]
        public void S2C_0x00E_CharNpc_ChocoboLook_IsTheRaceWhole()
        {
            byte[] payload = Convert.FromHexString(
                "DC710501DC0157FEDBB980C377BE7FBF4CB76642150000003232640000190000000000200000000000000000070022000000000000000100000000000000000000000000");
            var npc = new S2C_0x00E_CharNpc(payload);
            Assert.Equal(EntitySubKind.Chocobo, npc.SubKind);
            Assert.True(npc.IsEquippedLook);
            Assert.Equal(0u, npc.GetModelId());
            Assert.True(npc.TryGetEquippedLook(out byte race, out byte face, out ushort[] grapTable));
            Assert.Equal(34, race);
            Assert.Equal(0, face);
            Assert.Equal(new ushort[] { 34 << 8, 0, 0, 0, 1, 0, 0, 0, 0 }, grapTable);
        }

        [Fact]
        public void S2C_0x00E_CharNpc_DecodesStandardMonsterModelId()
        {
            byte[] payload = new byte[0x34];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x01000003);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 99);
            payload[6] = (byte)EntityUpdateFlags.Position;

            // look_t at offset 0x2C:
            // 0x2C: size = 0 (MODEL_STANDARD)
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2C, 2), 0);
            // 0x2E: modelid = 120 (Rabbit)
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2E, 2), 120);

            var npc = new S2C_0x00E_CharNpc(payload);
            Assert.True(npc.IsValid);
            Assert.Equal(0, npc.LookSize);
            Assert.False(npc.IsEquippedLook);
            Assert.Equal(120u, npc.GetModelId());
            Assert.False(npc.TryGetEquippedLook(out _, out _, out _));
        }

        [Fact]
        public void EntityPacketModule_HandleCharNpc_TellsMonstersFromNpcsAndSpacesNames()
        {
            var world = new WorldState();
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, new LocalPlayerState(), (c, e) => Task.CompletedTask).Register(dispatcher);

            byte[] Packet(uint id, ushort index, EntityUpdateFlags flags, byte status, byte hitbox = 0, string name = "")
            {
                byte[] payload = new byte[0x48];
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), id);
                BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), index);
                payload[6] = (byte)flags;
                payload[26] = 100;
                payload[28] = status; // packet byte 0x20: Flags1, bit 0 = MonsterFlag
                payload[0x21] = hitbox; // packet byte 0x25: Flags2.g, the hitbox size x 10
                System.Text.Encoding.ASCII.GetBytes(name).CopyTo(payload.AsSpan(0x30));
                return payload;
            }
            void Send(byte[] payload) => dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 1), payload);

            // All below index 1024: the monster flag decides, whatever the hitbox size (Bibiki Bay: rarab 12, dhalmel 37).
            Send(Packet(0x01004010, 16, EntityUpdateFlags.Position | EntityUpdateFlags.General | EntityUpdateFlags.Name, 1, 12, "Island_Rarab"));
            Send(Packet(0x01004077, 119, EntityUpdateFlags.Position | EntityUpdateFlags.General | EntityUpdateFlags.Name, 1, 37, "Marine_Dhalmel"));
            Send(Packet(0x01004020, 32, EntityUpdateFlags.Position | EntityUpdateFlags.General | EntityUpdateFlags.Name, 0, 12, "Mahol"));
            Assert.True(world.TryGetByServerId(0x01004077, out var dhalmel));
            Assert.Equal(EntityType.Monster, dhalmel!.Type);
            Assert.True(world.TryGetByServerId(0x01004010, out var rarab));
            Assert.True(world.TryGetByServerId(0x01004020, out var npc));
            Assert.Equal(EntityType.Monster, rarab!.Type);
            Assert.Equal("Island Rarab", rarab.Name);
            Assert.Equal(EntityType.Npc, npc!.Type);

            // A position-only update, then death (status Disappear: flag cleared), keep the monster a monster.
            Send(Packet(0x01004010, 16, EntityUpdateFlags.Position, 1));
            Assert.Equal(EntityType.Monster, rarab.Type);
            Send(Packet(0x01004010, 16, EntityUpdateFlags.General, 2));
            Assert.Equal(EntityType.Monster, rarab.Type);
        }

        [Fact]
        public void EntityPacketModule_HandleCharNpc_TrustFlagMakesATrust()
        {
            var world = new WorldState();
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, new LocalPlayerState(), (c, e) => Task.CompletedTask).Register(dispatcher);

            byte[] Packet(uint id, ushort index, EntityUpdateFlags flags, byte flags3)
            {
                byte[] payload = new byte[0x48];
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), id);
                BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), index);
                payload[6] = (byte)flags;
                payload[36] = flags3; // packet byte 0x28: Flags3, bit 0 = TrustFlag (LSB writes 0x45 for Trusts)
                return payload;
            }
            void Send(byte[] payload) => dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 1), payload);

            Send(Packet(0x01A00700, 1792, EntityUpdateFlags.Position | EntityUpdateFlags.General, 0x45));
            Send(Packet(0x01A00701, 1793, EntityUpdateFlags.Position | EntityUpdateFlags.General, 0x00));
            Assert.True(world.TryGetByServerId(0x01A00700, out var trust));
            Assert.Equal(EntityType.Trust, trust!.Type);
            Assert.True(world.TryGetByServerId(0x01A00701, out var other));
            Assert.Equal(EntityType.Monster, other!.Type);

            // Once known as a Trust it stays one.
            Send(Packet(0x01A00700, 1792, EntityUpdateFlags.Position, 0x00));
            Assert.Equal(EntityType.Trust, trust.Type);
        }

        [Fact]
        public void EntityPacketModule_HandleCharNpc_PopulatesEquippedLookOnEntity()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState();
            var dispatcher = new PacketDispatcher();
            var module = new EntityPacketModule(world, localPlayer, (c, e) => Task.CompletedTask);
            module.Register(dispatcher);

            byte[] payload = new byte[0x44];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x01000004);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 55); // ActorIndex
            payload[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.Name | EntityUpdateFlags.Model);

            // look_t: size = 1 (MODEL_EQUIPPED), race = 1 (HumeMale), face = 5
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2C, 2), 1);
            payload[0x2E] = 5;
            payload[0x2F] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x30, 2), 10); // Head
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x32, 2), 20); // Body

            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 1), payload);

            Assert.True(world.TryGetByTargetIndex(55, out var entity));
            Assert.NotNull(entity);
            Assert.Equal(0u, entity.Appearance.ModelId);
            Assert.Equal(9, entity.Appearance.GrapIdTable.Length);
            Assert.Equal((1 << 8) | 5, entity.Appearance.FaceModel);
            Assert.Equal(10, entity.Appearance.Head);
            Assert.Equal(20, entity.Appearance.Body);
        }

        /// <summary>
        /// #532: retail spawns Port Windurst's Pankii-Mankii (index 125) with send flags 0x57 and a Tarutaru gear look, then
        /// sends updates with no send flags whose look bytes are zero but for SubKind 1. Those must not replace the look
        /// (read as a look, race 0 became the Hume male). Payloads are the first 0x44 bytes of the retail packets
        /// (gordian_system_20261112.log, 08:26:54).
        /// </summary>
        [Fact]
        public void EntityPacketModule_HandleCharNpc_GearLookWithoutModelFlagKeepsTheLook()
        {
            var world = new WorldState();
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, new LocalPlayerState(), (c, e) => Task.CompletedTask).Register(dispatcher);
            void Send(byte[] payload) => dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 1), payload);

            byte[] spawn = new byte[0x50];
            BinaryPrimitives.WriteUInt32LittleEndian(spawn.AsSpan(0, 4), 0x010F007D);
            BinaryPrimitives.WriteUInt16LittleEndian(spawn.AsSpan(4, 2), 125);
            spawn[6] = 0x57;
            Convert.FromHexString("010000050010012001300140015000600070000000000000").CopyTo(spawn.AsSpan(0x2C));
            Send(spawn);

            Assert.True(world.TryGetByServerId(0x010F007D, out var npc));
            Assert.Equal((5 << 8) | 0, npc!.Appearance.FaceModel);
            Assert.Equal(0x1000, npc.Appearance.Head);

            byte[] refresh = new byte[0x50];
            BinaryPrimitives.WriteUInt32LittleEndian(refresh.AsSpan(0, 4), 0x010F007D);
            BinaryPrimitives.WriteUInt16LittleEndian(refresh.AsSpan(4, 2), 125);
            refresh[0x2C] = 1; // SubKind 1, the rest of the look zero
            var decoded = new S2C_0x00E_CharNpc(refresh);
            Assert.False(decoded.TryGetEquippedLook(out _, out _, out _));
            Send(refresh);

            Assert.Equal((5 << 8) | 0, npc.Appearance.FaceModel);
            Assert.Equal(0x1000, npc.Appearance.Head);
            Assert.Equal(0u, npc.Appearance.ModelId);
        }

        /// <summary>
        /// #533 round 2: a same-zone Home Point warp on retail sends the destination Home Point (Windurst Waters #3,
        /// 0x010EE09A, index 154, model 51) a full update, a despawn and then a name-only update (send flags 0x08, the rest
        /// zero). It must come back where it was, with its model, not as a new entity at 0,0,0.
        /// </summary>
        [Fact]
        public void EntityPacketModule_HandleCharNpc_PartialUpdateAfterDespawnKeepsTheLastState()
        {
            var world = new WorldState();
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, new LocalPlayerState(), (c, e) => Task.CompletedTask).Register(dispatcher);
            void Send(byte[] payload) => dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 1), payload);
            byte[] Packet(EntityUpdateFlags flags, float x = 0, float y = 0, float z = 0, ushort model = 0)
            {
                byte[] payload = new byte[0x40];
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x010EE09A);
                BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 154);
                payload[6] = (byte)flags;
                BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8, 4), x);
                BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(12, 4), y);
                BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(16, 4), z);
                payload[26] = (byte)(model == 0 ? 0 : 100);
                BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2E, 2), model);
                return payload;
            }

            Send(Packet((EntityUpdateFlags)0x0F, 5, -4, -175, model: 51));
            Send(Packet(EntityUpdateFlags.Despawn));
            Assert.False(world.TryGetByServerId(0x010EE09A, out _));

            Send(Packet(EntityUpdateFlags.Name));
            Assert.True(world.TryGetByServerId(0x010EE09A, out var homePoint));
            Assert.True(homePoint!.IsSpawned);
            Assert.Equal(5f, homePoint.Position.X);
            Assert.Equal(-175f, homePoint.Position.Z);
            Assert.Equal(51u, homePoint.Appearance.ModelId);

            // A zone change forgets despawned entities: a name-only update then makes a new one.
            Send(Packet(EntityUpdateFlags.Despawn));
            world.Clear();
            Send(Packet(EntityUpdateFlags.Name));
            Assert.True(world.TryGetByServerId(0x010EE09A, out var fresh));
            Assert.Equal(0u, fresh!.Appearance.ModelId);
        }

        /// <summary>
        /// An update with no send flags makes no entity (retail's flag-0 refreshes, #532) and leaves a despawned one kept for
        /// the partial update that brings it back.
        /// </summary>
        [Fact]
        public void EntityPacketModule_HandleCharNpc_FlagZeroUpdateMakesNoEntity()
        {
            var world = new WorldState();
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, new LocalPlayerState(), (c, e) => Task.CompletedTask).Register(dispatcher);
            void Send(byte[] payload) => dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 1), payload);

            byte[] spawn = new byte[0x40];
            BinaryPrimitives.WriteUInt32LittleEndian(spawn.AsSpan(0, 4), 0x010EE09A);
            BinaryPrimitives.WriteUInt16LittleEndian(spawn.AsSpan(4, 2), 154);
            spawn[6] = 0x0F;
            BinaryPrimitives.WriteSingleLittleEndian(spawn.AsSpan(8, 4), 5f);
            BinaryPrimitives.WriteUInt16LittleEndian(spawn.AsSpan(0x2E, 2), 51);
            Send(spawn);
            byte[] despawn = (byte[])spawn.Clone();
            despawn[6] = (byte)EntityUpdateFlags.Despawn;
            Send(despawn);
            byte[] refresh = (byte[])spawn.Clone();
            refresh[6] = 0;
            Send(refresh);

            Assert.False(world.TryGetByServerId(0x010EE09A, out _));

            byte[] name = (byte[])spawn.Clone();
            name[6] = (byte)EntityUpdateFlags.Name;
            Send(name);
            Assert.True(world.TryGetByServerId(0x010EE09A, out var entity));
            Assert.Equal(5f, entity!.Position.X);
        }

        [Fact]
        public void S2C_0x00E_CharNpc_StatusBitsDoNotLeakIntoSubKind()
        {
            byte[] payload = new byte[0x34];
            // SubKind:3 = 0 (standard model) with Status bits set above it.
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2C, 2), (ushort)(0 | (0x155 << 3)));
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2E, 2), 300);
            payload[0x26] = 0xFC | 0x05; // MonStat 5 plus neighbouring flags3 bits

            var npc = new S2C_0x00E_CharNpc(payload);
            Assert.Equal(0, npc.LookSize);
            Assert.False(npc.IsEquippedLook);
            Assert.Equal(300u, npc.GetModelId());
            Assert.Equal(5, npc.AnimationSub);
        }

        [Fact]
        public void S2C_0x00E_CharNpc_ElevatorEndTimeIsU32()
        {
            byte[] payload = new byte[0x44];
            payload[0x2C] = (byte)EntitySubKind.Elevator;
            Encoding.ASCII.GetBytes("_2d1").CopyTo(payload.AsSpan(0x30));
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0x34, 4), 123456);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0x38, 4), 300); // EndTime above one byte

            var npc = new S2C_0x00E_CharNpc(payload);
            Assert.True(npc.TryGetTransport(out string id, out uint legStart, out uint travel));
            Assert.Equal("_2d1", id);
            Assert.Equal(123456u, legStart);
            Assert.Equal(300u, travel);
        }

        [Fact]
        public void S2C_0x00E_CharNpc_NameIsAtMostSixteenBytes()
        {
            byte[] payload = new byte[0x48];
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 1800); // spawnable
            payload[6] = (byte)EntityUpdateFlags.Name;
            Encoding.ASCII.GetBytes("ABCDEFGHIJKLMNOPQRSTUVWX").CopyTo(payload.AsSpan(0x30));

            Assert.Equal("ABCDEFGHIJKLMNOP", new S2C_0x00E_CharNpc(payload).GetName());
        }

        [Fact]
        public void S2C_0x00E_CharNpc_StaticNpcRenameSkipsHasNameByte()
        {
            byte[] payload = new byte[0x48];
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 100); // static NPC
            payload[6] = (byte)EntityUpdateFlags.Name;
            payload[0x30] = 1; // HasName
            Encoding.ASCII.GetBytes("Moogle").CopyTo(payload.AsSpan(0x31));

            Assert.Equal("Moogle", new S2C_0x00E_CharNpc(payload).GetName());
        }

        [Fact]
        public void S2C_0x00E_CharNpc_Name2ReadsFromPacket0x44()
        {
            byte[] payload = new byte[0x50];
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 1900); // spawnable
            payload[6] = (byte)(EntityUpdateFlags.Model | EntityUpdateFlags.Name2);
            payload[0x2C] = (byte)EntitySubKind.Equipped;
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2E, 2), 0x0201); // GrapIDTbl[0]
            Encoding.ASCII.GetBytes("Shantotto").CopyTo(payload.AsSpan(0x40));

            var npc = new S2C_0x00E_CharNpc(payload);
            Assert.False(npc.HasName);
            Assert.True(npc.HasName2);
            Assert.Equal("Shantotto", npc.GetName());

            // A static NPC's Name2 name is used only when it starts with a printable character.
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 50);
            Assert.Equal("Shantotto", new S2C_0x00E_CharNpc(payload).GetName());
            payload[0x40] = (byte)' ';
            Assert.Equal(string.Empty, new S2C_0x00E_CharNpc(payload).GetName());
        }

        [Fact]
        public void S2C_0x00E_CharNpc_DoorEntity_ReturnsZeroModelId()
        {
            // MODEL_DOOR has LookSize == 2 — should never produce a monster model ID
            byte[] payload = new byte[0x34];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x01000005);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 200);

            // look_t: size = 2 (MODEL_DOOR)
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2C, 2), 2);
            // 0x2E: set to a non-zero value that should NOT be interpreted as modelId
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2E, 2), 9999);

            var npc = new S2C_0x00E_CharNpc(payload);
            Assert.Equal(2, npc.LookSize);
            Assert.False(npc.IsEquippedLook);
            Assert.Equal(0u, npc.GetModelId()); // Must return 0, not 9999
        }

        [Fact]
        public void EntityPacketModule_StationaryNpc_SpawnsWithZeroSpeed()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState();
            var dispatcher = new PacketDispatcher();
            var module = new EntityPacketModule(world, localPlayer, (c, e) => Task.CompletedTask);
            module.Register(dispatcher);

            byte[] payload = new byte[0x34];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x01000007);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 300);
            payload[6] = (byte)EntityUpdateFlags.Position;
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8, 4), 10.0f); // X
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(12, 4), 0.0f);  // Y
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(16, 4), 20.0f); // Z
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20, 4), 8);    // Flags0 with MovTime = 8 (like Horatius in npcs.yaml)
            payload[24] = 50; // Speed stat = 50

            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 1), payload);

            Assert.True(world.TryGetByServerId(0x01000007, out var entity));
            Assert.NotNull(entity);
            // On spawn, entity should be stationary with Speed = 0
            Assert.Equal(0, entity.Speed);

            // Dispatch another update at the exact same coordinates
            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 2), payload);
            Assert.Equal(0, entity.Speed);
        }

        [Fact]
        public void EntityPacketModule_NpcMovement_UpdatesSpeedOnDisplacement()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState();
            var dispatcher = new PacketDispatcher();
            var module = new EntityPacketModule(world, localPlayer, (c, e) => Task.CompletedTask);
            module.Register(dispatcher);

            byte[] payload = new byte[0x34];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x01000008);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 301);
            payload[6] = (byte)EntityUpdateFlags.Position;
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8, 4), 10.0f);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(12, 4), 0.0f);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(16, 4), 20.0f);
            payload[24] = 50;

            // 1. Initial spawn at (10, 0, 20) -> Speed = 0
            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 1), payload);
            Assert.True(world.TryGetByServerId(0x01000008, out var entity));
            Assert.Equal(0, entity!.Speed);

            // 2. Displaced to (12, 0, 20) -> dist = 2.0 > 0.05 -> Speed = 50
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8, 4), 12.0f);
            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 2), payload);
            Assert.Equal(50, entity.Speed);

            // 3. Stays at (12, 0, 20) -> dist = 0 -> Speed = 0 once the render position arrives there
            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 3), payload);
            Assert.True(entity.StopOnArrival);
            for (int i = 0; i < 60; i++)
            {
                // Render well past the playback delay so the motion timeline plays out fully
                entity.InterpolatePosition(1.0f / 60.0f, WorldEntity.ClockSeconds + 10.0);
            }
            Assert.Equal(0, entity.Speed);
        }

        [Fact]
        public void EntityPacketModule_CharNpc_StoresWireRotationUnchanged()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState();
            var dispatcher = new PacketDispatcher();
            var module = new EntityPacketModule(world, localPlayer, (c, e) => Task.CompletedTask);
            module.Register(dispatcher);

            byte[] payload = new byte[0x34];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x01000009);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 302);
            payload[6] = (byte)EntityUpdateFlags.Position;
            // Wire South is 64 in LandSandBoat
            payload[7] = 64;
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8, 4), 10.0f);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(12, 4), 0.0f);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(16, 4), 20.0f);

            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 1), payload);
            Assert.True(world.TryGetByServerId(0x01000009, out var entity));
            // Stored as-is: GordianXI headings use the wire convention
            Assert.Equal(64, entity!.Direction);

            // Wire North is 192 in LandSandBoat
            payload[7] = 192;
            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 2), payload);

            // Facing plays back in step with position; a turn in place while at rest applies on the next rendered frame
            entity.InterpolatePosition(1.0f / 60.0f, WorldEntity.ClockSeconds + (1.0 / 60.0));
            Assert.Equal(192, entity.Direction);
        }

        [Fact]
        public void EntityPacketModule_CharPc_MovTime_ImmediateLocomotionWithoutDistanceThreshold()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState { ServerId = 0x01000001 };
            var dispatcher = new PacketDispatcher();
            var module = new EntityPacketModule(world, localPlayer, (c, e) => Task.CompletedTask);
            module.Register(dispatcher);

            byte[] payload = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x01000002); // Remote PC
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 205);
            payload[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.General);
            payload[7] = 0;
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8, 4), 10.0f);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(12, 4), 0.0f);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(16, 4), 20.0f);
            // Flags0 with MovTime = 1 (StationaryRunCount)
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20, 4), 1);
            payload[24] = 50; // Speed stat

            // 1. Initial spawn at (10, 0, 20) with MovTime=1 -> Speed = 0
            dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(payload.Length + 4), 1), payload);
            Assert.True(world.TryGetByServerId(0x01000002, out var entity));
            Assert.Equal(0, entity!.Speed);

            // 2. Begins moving: small displacement (10.02, 0, 20) where dist = 0.02 <= 0.05,
            // but MovTime = 9 (InitialRunCount / active locomotion). Speed must become 50 immediately!
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8, 4), 10.02f);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20, 4), 9);
            dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(payload.Length + 4), 2), payload);
            Assert.Equal(50, entity.Speed);

            // 3. Continues moving with full displacement (12.0, 0, 20) and MovTime = 15 -> Speed remains active
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8, 4), 12.0f);
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20, 4), 15);
            dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(payload.Length + 4), 3), payload);
            Assert.True(entity.Speed > 0);

            // 4. Stops moving: same position (12.0, 0, 20) with MovTime = 1 (StationaryRunCount) -> Speed drops to 0
            // once the render position reaches it
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20, 4), 1);
            dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(payload.Length + 4), 4), payload);
            for (int i = 0; i < 60; i++)
            {
                // Render well past the playback delay so the motion timeline plays out fully
                entity.InterpolatePosition(1.0f / 60.0f, WorldEntity.ClockSeconds + 10.0);
            }
            Assert.Equal(0, entity.Speed);
        }

        [Fact]
        public void EntityPacketModule_CharNpc_ParsesAnimationSub()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState();
            var dispatcher = new PacketDispatcher();
            var module = new EntityPacketModule(world, localPlayer, (c, e) => Task.CompletedTask);
            module.Register(dispatcher);

            byte[] payload = new byte[0x34];
            BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x01004008);
            BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 305);
            payload[6] = (byte)EntityUpdateFlags.Position;
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8, 4), 10.0f);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(12, 4), 0.0f);
            BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(16, 4), 20.0f);
            payload[0x26] = 5; // AnimationSub = 5 (Uragnite in shell)

            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 1), payload);

            Assert.True(world.TryGetByServerId(0x01004008, out var entity));
            Assert.NotNull(entity);
            Assert.Equal(5, entity.AnimationSub);
        }

        [Fact]
        public void EntityPacketModule_CharPc_PositionOnlyUpdate_PreservesAnimationStateAndClaimServerId()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState();
            var dispatcher = new PacketDispatcher();
            var module = new EntityPacketModule(world, localPlayer, (c, e) => Task.CompletedTask);
            module.Register(dispatcher);

            // 1. Initial spawn packet carrying General and ClaimStatus: engaged in combat (ServerStatus = 1, BtTargetId = 0xDEADBEEF)
            byte[] spawnPayload = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(spawnPayload.AsSpan(0, 4), 0x01020304);
            BinaryPrimitives.WriteUInt16LittleEndian(spawnPayload.AsSpan(4, 2), 0x0123);
            spawnPayload[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.General | EntityUpdateFlags.ClaimStatus | EntityUpdateFlags.Model | EntityUpdateFlags.Name);
            spawnPayload[26] = 100; // Hpp
            spawnPayload[27] = 1;   // ServerStatus = 1 (Engaged)
            BinaryPrimitives.WriteUInt32LittleEndian(spawnPayload.AsSpan(40, 4), 0xDEADBEEF); // BtTargetId

            dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(spawnPayload.Length + 4), 1), spawnPayload);

            Assert.True(world.TryGetByServerId(0x01020304, out var entity));
            Assert.Equal(1, entity.AnimationState);
            Assert.Equal(0xDEADBEEFu, entity.ClaimServerId);

            // 2. Position-only update packet (retail FFXI / LSB leaves ServerStatus and BtTargetId 0 on wire)
            byte[] posOnlyPayload = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(posOnlyPayload.AsSpan(0, 4), 0x01020304);
            BinaryPrimitives.WriteUInt16LittleEndian(posOnlyPayload.AsSpan(4, 2), 0x0123);
            posOnlyPayload[6] = (byte)EntityUpdateFlags.Position; // Position ONLY
            posOnlyPayload[27] = 0; // zeroed in packet payload
            BinaryPrimitives.WriteUInt32LittleEndian(posOnlyPayload.AsSpan(40, 4), 0); // zeroed in packet payload

            dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(posOnlyPayload.Length + 4), 2), posOnlyPayload);

            // Must preserve combat engagement and claim target so weapons do not flicker to sheathed
            Assert.Equal(1, entity.AnimationState);
            Assert.Equal(0xDEADBEEFu, entity.ClaimServerId);
        }

        /// <summary>
        /// #577: LandSandBoat (char_update.cpp) and XiPackets (0x000D sendflags_t) fill Flags1-3 only with the General send
        /// flag. A position-only update after a full one must keep the size class and the hidden / invisible / sleep /
        /// charm / non-blocking flags (a Large player was drawn Small while running).
        /// </summary>
        [Fact]
        public void EntityPacketModule_CharPc_PositionOnlyUpdate_KeepsGeneralOnlyFlags()
        {
            var world = new WorldState();
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, new LocalPlayerState(), (c, e) => Task.CompletedTask).Register(dispatcher);

            byte[] full = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(full.AsSpan(0, 4), 0x01020305);
            BinaryPrimitives.WriteUInt16LittleEndian(full.AsSpan(4, 2), 0x0124);
            full[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.General | EntityUpdateFlags.ClaimStatus | EntityUpdateFlags.Model | EntityUpdateFlags.Name);
            full[26] = 100;
            // Flags1: HideFlag (1), SleepFlag (2), GraphSize 2 (bits 9-10), InvisFlag (29). Flags2: CharmFlag (27).
            // Flags3: NewCharacterFlag (23), MentorFlag (24), non-blocking (28).
            BinaryPrimitives.WriteUInt32LittleEndian(full.AsSpan(28, 4), (1u << 1) | (1u << 2) | (2u << 9) | (1u << 29));
            BinaryPrimitives.WriteUInt32LittleEndian(full.AsSpan(32, 4), 1u << 27);
            BinaryPrimitives.WriteUInt32LittleEndian(full.AsSpan(36, 4), (1u << 23) | (1u << 24) | (1u << 28));
            dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(full.Length + 4), 1), full);

            Assert.True(world.TryGetByServerId(0x01020305, out var entity));
            var player = Assert.IsType<PlayerEntity>(entity);
            Assert.Equal(2, player.GraphSize);
            Assert.True(player.IsHidden && player.IsSleeping && player.IsInvisible && player.IsCharmed && player.IsNonBlocking);
            Assert.True(player.IsNewPlayer && player.IsMentor);

            byte[] moved = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(moved.AsSpan(0, 4), 0x01020305);
            BinaryPrimitives.WriteUInt16LittleEndian(moved.AsSpan(4, 2), 0x0124);
            moved[6] = (byte)EntityUpdateFlags.Position;
            BinaryPrimitives.WriteSingleLittleEndian(moved.AsSpan(8, 4), 3f);
            dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(moved.Length + 4), 2), moved);

            Assert.Equal(2, player.GraphSize);
            Assert.True(player.IsHidden && player.IsSleeping && player.IsInvisible && player.IsCharmed && player.IsNonBlocking);
            Assert.True(player.IsNewPlayer && player.IsMentor);

            // The next General update is the one that changes them.
            byte[] general = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(general.AsSpan(0, 4), 0x01020305);
            BinaryPrimitives.WriteUInt16LittleEndian(general.AsSpan(4, 2), 0x0124);
            general[6] = (byte)EntityUpdateFlags.General;
            general[26] = 100;
            BinaryPrimitives.WriteUInt32LittleEndian(general.AsSpan(28, 4), 1u << 9);
            dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(general.Length + 4), 3), general);

            Assert.Equal(1, player.GraphSize);
            Assert.False(player.IsHidden || player.IsSleeping || player.IsInvisible || player.IsCharmed || player.IsNonBlocking);
            Assert.False(player.IsNewPlayer || player.IsMentor);
        }

        /// <summary>
        /// #577: on 0x00E LandSandBoat writes the status into Flags1's low byte (HideFlag, SleepFlag) in every update, but
        /// the rest of Flags1 (GraphSize, InvisFlag) only with General (entity_update.cpp, UPDATE_HP).
        /// </summary>
        [Fact]
        public void EntityPacketModule_CharNpc_PositionOnlyUpdate_KeepsSizeAndInvisibility()
        {
            var world = new WorldState();
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, new LocalPlayerState(), (c, e) => Task.CompletedTask).Register(dispatcher);

            byte[] full = new byte[0x48];
            BinaryPrimitives.WriteUInt32LittleEndian(full.AsSpan(0, 4), 0x01004009);
            BinaryPrimitives.WriteUInt16LittleEndian(full.AsSpan(4, 2), 306);
            full[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.General | EntityUpdateFlags.Name);
            full[26] = 100;
            BinaryPrimitives.WriteUInt32LittleEndian(full.AsSpan(28, 4), 1u | (2u << 9) | (1u << 29));
            System.Text.Encoding.ASCII.GetBytes("Goblin").CopyTo(full.AsSpan(0x30));
            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(full.Length + 4), 1), full);

            Assert.True(world.TryGetByServerId(0x01004009, out var mob));
            Assert.Equal(2, mob.GraphSize);
            Assert.True(mob.IsInvisible);

            byte[] moved = new byte[0x48];
            BinaryPrimitives.WriteUInt32LittleEndian(moved.AsSpan(0, 4), 0x01004009);
            BinaryPrimitives.WriteUInt16LittleEndian(moved.AsSpan(4, 2), 306);
            moved[6] = (byte)EntityUpdateFlags.Position;
            BinaryPrimitives.WriteUInt32LittleEndian(moved.AsSpan(28, 4), 1u | (1u << 1)); // status byte only: Disappear
            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(moved.Length + 4), 2), moved);

            Assert.Equal(2, mob.GraphSize);
            Assert.True(mob.IsInvisible);
            Assert.True(mob.IsHidden); // the status byte is read from a position update
        }

        /// <summary>
        /// #777: a player who turns invisible in view keeps the body until the action lands; one who comes into view
        /// invisible is never drawn to others.
        /// </summary>
        [Fact]
        public void EntityPacketModule_CharPc_InvisFlag_KeepsTheBodyOnlyWhenTurnedOnInView()
        {
            var world = new WorldState();
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, new LocalPlayerState(), (c, e) => Task.CompletedTask).Register(dispatcher);

            byte[] Update(uint id, bool invisible)
            {
                byte[] payload = new byte[0x70];
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), id);
                BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), (ushort)(id & 0x3FF));
                payload[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.General);
                payload[26] = 100;
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(28, 4), invisible ? 1u << 29 : 0u);
                return payload;
            }
            void Send(byte[] payload) => dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(payload.Length + 4), 1), payload);

            Send(Update(0x01020306, invisible: false));
            Send(Update(0x01020306, invisible: true));
            Assert.True(world.TryGetByServerId(0x01020306, out var turned));
            Assert.True(turned.IsInvisible && turned.KeepsInvisibleBody && turned.IsDrawnToOthers);

            Send(Update(0x01020307, invisible: true));
            Assert.True(world.TryGetByServerId(0x01020307, out var arrived));
            Assert.True(arrived.IsInvisible);
            Assert.False(arrived.KeepsInvisibleBody || arrived.IsDrawnToOthers);
        }

        /// <summary>#777: a monster that turns invisible in view keeps its body as a player does; one back from a despawn does not.</summary>
        [Fact]
        public void EntityPacketModule_CharNpc_InvisFlag_KeepsTheBodyOnlyWhenTurnedOnInView()
        {
            var world = new WorldState();
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, new LocalPlayerState(), (c, e) => Task.CompletedTask).Register(dispatcher);

            byte[] Update(bool invisible, EntityUpdateFlags flags = EntityUpdateFlags.Position | EntityUpdateFlags.General)
            {
                byte[] payload = new byte[0x48];
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), 0x0100400A);
                BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 307);
                payload[6] = (byte)flags;
                payload[26] = 100;
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(28, 4), invisible ? 1u << 29 : 0u);
                return payload;
            }
            void Send(byte[] payload) => dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(payload.Length + 4), 1), payload);

            Send(Update(invisible: false));
            Send(Update(invisible: true));
            Assert.True(world.TryGetByServerId(0x0100400A, out var mob));
            Assert.True(mob.KeepsInvisibleBody && mob.IsDrawnToOthers);

            // It despawns with its body kept, and comes back invisible: nothing kept is drawn again.
            Send(Update(invisible: true, EntityUpdateFlags.Despawn));
            Send(Update(invisible: true, EntityUpdateFlags.General));
            Assert.True(world.TryGetByServerId(0x0100400A, out var back));
            Assert.True(back.IsInvisible);
            Assert.False(back.KeepsInvisibleBody || back.IsDrawnToOthers);
        }

        [Fact]
        public void EntityPacketModule_CharNpc_PositionOnlyUpdate_PreservesAnimationStateAndClaimServerId()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState();
            var dispatcher = new PacketDispatcher();
            var module = new EntityPacketModule(world, localPlayer, (c, e) => Task.CompletedTask);
            module.Register(dispatcher);

            // 1. Initial spawn packet carrying General and ClaimStatus: engaged (ServerStatus = 1, ClaimId = 0xCAFEBABE)
            byte[] spawnPayload = new byte[0x34];
            BinaryPrimitives.WriteUInt32LittleEndian(spawnPayload.AsSpan(0, 4), 0x01004008);
            BinaryPrimitives.WriteUInt16LittleEndian(spawnPayload.AsSpan(4, 2), 305);
            spawnPayload[6] = (byte)(EntityUpdateFlags.Position | EntityUpdateFlags.General | EntityUpdateFlags.ClaimStatus | EntityUpdateFlags.Name);
            spawnPayload[26] = 100; // Hpp (0x1A)
            spawnPayload[27] = 1;   // ServerStatus = 1 (Engaged, 0x1B)
            spawnPayload[0x26] = 2; // AnimationSub = 2 (0x26 = 38)
            BinaryPrimitives.WriteUInt32LittleEndian(spawnPayload.AsSpan(40, 4), 0xCAFEBABE); // ClaimId (40 = 0x28)

            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(spawnPayload.Length + 4), 1), spawnPayload);

            Assert.True(world.TryGetByServerId(0x01004008, out var entity));
            Assert.Equal(1, entity.AnimationState);
            Assert.Equal(2, entity.AnimationSub);
            Assert.Equal(0xCAFEBABEu, entity.ClaimServerId);

            // 2. Position-only update packet
            byte[] posOnlyPayload = new byte[0x34];
            BinaryPrimitives.WriteUInt32LittleEndian(posOnlyPayload.AsSpan(0, 4), 0x01004008);
            BinaryPrimitives.WriteUInt16LittleEndian(posOnlyPayload.AsSpan(4, 2), 305);
            posOnlyPayload[6] = (byte)EntityUpdateFlags.Position; // Position ONLY
            posOnlyPayload[27] = 0; // zeroed in packet payload
            posOnlyPayload[0x26] = 0; // zeroed in packet payload
            BinaryPrimitives.WriteUInt32LittleEndian(posOnlyPayload.AsSpan(40, 4), 0); // zeroed in packet payload

            dispatcher.Dispatch(new PacketHeader(S2C_0x00E_CharNpc.PacketId, (ushort)(posOnlyPayload.Length + 4), 2), posOnlyPayload);

            // Must preserve combat engagement, stance, and claim target
            Assert.Equal(1, entity.AnimationState);
            Assert.Equal(2, entity.AnimationSub);
            Assert.Equal(0xCAFEBABEu, entity.ClaimServerId);
        }

        [Fact]
        public void EntityPacketModule_CharPc_StopPacket_SetsZeroSpeedAndSettlesPosition()
        {
            var world = new WorldState();
            var localPlayer = new LocalPlayerState();
            var dispatcher = new PacketDispatcher();
            var module = new EntityPacketModule(world, localPlayer, (c, e) => Task.CompletedTask);
            module.Register(dispatcher);

            // 1. Remote player starts moving backward (MovTime = 5, moving from Z=0 to Z=5)
            byte[] movePayload = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(movePayload.AsSpan(0, 4), 0x01020304);
            BinaryPrimitives.WriteUInt16LittleEndian(movePayload.AsSpan(4, 2), 0x0123);
            movePayload[6] = (byte)EntityUpdateFlags.Position;
            BinaryPrimitives.WriteSingleLittleEndian(movePayload.AsSpan(8, 4), 0f); // X
            BinaryPrimitives.WriteSingleLittleEndian(movePayload.AsSpan(12, 4), 0f); // Y
            BinaryPrimitives.WriteSingleLittleEndian(movePayload.AsSpan(16, 4), 5f); // Z
            BinaryPrimitives.WriteUInt32LittleEndian(movePayload.AsSpan(20, 4), 5); // MovTime = 5 (> 1, moving)

            dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(movePayload.Length + 4), 1), movePayload);
            Assert.True(world.TryGetByServerId(0x01020304, out var entity));
            var player = Assert.IsAssignableFrom<PlayerEntity>(entity);

            // Render-side chase has carried the player part of the way (it never passes the server position)
            player.Position = new Vector3(0f, 0f, 4f);
            player.LocomotionDirection = LocomotionDirection.Backward;

            // 2. Stop packet arrives (MovTime = 0, final stop position Z = 5.2)
            byte[] stopPayload = new byte[0x70];
            BinaryPrimitives.WriteUInt32LittleEndian(stopPayload.AsSpan(0, 4), 0x01020304);
            BinaryPrimitives.WriteUInt16LittleEndian(stopPayload.AsSpan(4, 2), 0x0123);
            stopPayload[6] = (byte)EntityUpdateFlags.Position;
            BinaryPrimitives.WriteSingleLittleEndian(stopPayload.AsSpan(8, 4), 0f); // X
            BinaryPrimitives.WriteSingleLittleEndian(stopPayload.AsSpan(12, 4), 0f); // Y
            BinaryPrimitives.WriteSingleLittleEndian(stopPayload.AsSpan(16, 4), 5.2f); // Z
            BinaryPrimitives.WriteUInt32LittleEndian(stopPayload.AsSpan(20, 4), 0); // MovTime = 0 (stationary)

            dispatcher.Dispatch(new PacketHeader(S2C_0x00D_CharPc.PacketId, (ushort)(stopPayload.Length + 4), 2), stopPayload);

            // No snap: the player keeps moving and finishes the last stretch to the stop position
            Assert.Equal(new Vector3(0f, 0f, 4f), player.Position);
            Assert.Equal(new Vector3(0f, 0f, 5.2f), player.TargetPosition);
            Assert.True(player.StopOnArrival);

            for (int i = 0; i < 60; i++)
            {
                // Render well past the playback delay so the motion timeline plays out fully
                player.InterpolatePosition(1.0f / 60.0f, WorldEntity.ClockSeconds + 10.0);
            }

            // Settles at the stop position with speed = 0 once it arrives
            Assert.Equal(0, player.Speed);
            Assert.Equal(new Vector3(0f, 0f, 5.2f), player.Position);
            Assert.Equal(LocomotionDirection.Forward, player.LocomotionDirection);
        }

        [Fact]
        public void EntityPacketModule_CharStatus_UpdatesSpeedStat_NotTheStandingPlayersCurrentSpeed()
        {
            // 0x037 carries the movement speed stat (read by the locomotion controller from LocalPlayerState). The
            // entity's Speed is its current speed, which drives the walk/run animations: a status update must not make
            // a standing player take a step.
            var world = new WorldState();
            var localPlayer = new LocalPlayerState { ServerId = 0x12345678 };
            var localEnt = new PlayerEntity(localPlayer.ServerId, 100)
            {
                Speed = 0,
                SpeedBase = 50,
                IsSpawned = true
            };
            world.UpsertEntity(localEnt);

            var dispatcher = new PacketDispatcher();
            var module = new EntityPacketModule(world, localPlayer, (c, e) => Task.CompletedTask);
            module.Register(dispatcher);

            // S2C 0x037 payload (at least 0x58 bytes)
            byte[] statusPayload = new byte[0x60];
            BinaryPrimitives.WriteUInt32LittleEndian(statusPayload.AsSpan(32, 4), localPlayer.ServerId); // UniqueNo
            // Flags1 starts at offset 40
            // Speed is in bits 0..11: 80 (mount speed)
            // SpeedBase is in bits 17..24: 50
            uint flags1 = 80u | (50u << 17);
            BinaryPrimitives.WriteUInt32LittleEndian(statusPayload.AsSpan(40, 4), flags1);

            dispatcher.Dispatch(new PacketHeader(S2C_0x037_CharStatus.PacketId, (ushort)(statusPayload.Length + 4), 1), statusPayload);

            Assert.Equal(80, localPlayer.Speed);
            Assert.Equal(50, localPlayer.SpeedBase);
            Assert.Equal(0, localEnt.Speed);
            Assert.Equal(50, localEnt.SpeedBase);
        }

        private const uint RemotePcId = 0x0A0B0C0D;

        /// <summary>
        /// Drives an <see cref="EntityPacketModule"/> and the render-side playback of one remote PC on a shared fake clock.
        /// </summary>
        private sealed class RemotePcHarness
        {
            public readonly PacketDispatcher Dispatcher = new();
            public readonly WorldState World = new();
            public double Now = 1000.0;
            public readonly List<(double Time, Vector3 Position, bool Translating, Gordian.Core.Animation.AnimationCategory Animation)> Frames = new();

            public RemotePcHarness()
            {
                var module = new EntityPacketModule(World, new LocalPlayerState(), (chunk, enc) => Task.CompletedTask)
                {
                    Clock = () => Now
                };
                module.Register(Dispatcher);
            }

            public WorldEntity Pc
            {
                get
                {
                    Assert.True(World.TryGetByServerId(RemotePcId, out var pc));
                    return pc!;
                }
            }

            public void Send(float x, float z, ushort movTime, bool general = false)
            {
                byte[] payload = new byte[0x70];
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(0, 4), RemotePcId);
                BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4, 2), 0x0200);
                payload[6] = (byte)(EntityUpdateFlags.Position | (general ? EntityUpdateFlags.General : 0));
                BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(8, 4), x);
                BinaryPrimitives.WriteSingleLittleEndian(payload.AsSpan(16, 4), z);
                BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(20, 4), movTime);
                payload[24] = 50;
                payload[25] = 50;
                payload[26] = 100;
                Dispatcher.Dispatch(new PacketHeader(0x00D, (ushort)(payload.Length + 4), 1), payload);
            }

            /// <summary>
            /// Renders <paramref name="seconds"/> at 60 FPS, recording each frame's position and whether it was travelling.
            /// </summary>
            public void Render(float seconds)
            {
                const float dt = 1.0f / 60.0f;
                int frames = (int)MathF.Round(seconds * 60f);
                for (int i = 0; i < frames; i++)
                {
                    Now += dt;
                    Pc.InterpolatePosition(dt, Now);
                    var animation = Gordian.Engine.Animation.AnimationStateClassifier.Classify(Pc, isEngaged: false, isLocalPlayer: false);
                    Frames.Add((Now, Pc.Position, Pc.IsTranslating, animation));
                }
            }

            /// <summary>
            /// Asserts that once travel began it continued without a pause until the final position was reached.
            /// </summary>
            public void AssertContinuousTravel(double after = double.NegativeInfinity)
            {
                int first = Frames.FindIndex(f => f.Translating && f.Time >= after);
                int last = Frames.FindLastIndex(f => f.Translating);
                Assert.True(first >= 0, "never moved");
                for (int i = first; i <= last; i++)
                {
                    Assert.True(Frames[i].Translating, $"paused mid-run at t={Frames[i].Time - Frames[first].Time:F2}s");
                }
            }
        }

        [Fact]
        public void RemotePc_ShortMoveThenStop_WalksOnceWithoutOvershootOrReturn()
        {
            var h = new RemotePcHarness();
            h.Send(0f, 0f, movTime: 2, general: true);

            // 1 yalm in the first 12 ticks (0.2s), stopping 0.2 yalms further on
            h.Send(1.0f, 0f, movTime: 12);
            h.Render(0.6f);
            h.Send(1.2f, 0f, movTime: 2);
            h.Render(3.0f);

            float lastX = 0f;
            foreach (var frame in h.Frames)
            {
                Assert.True(frame.Position.X >= lastX - 0.0001f, $"moved backward: {frame.Position.X} < {lastX}");
                Assert.True(frame.Position.X <= 1.2001f, $"overshot: {frame.Position.X}");
                lastX = frame.Position.X;
            }
            h.AssertContinuousTravel();
            Assert.Equal(1.2f, h.Pc.Position.X, 3);
            Assert.Equal(0, h.Pc.Speed);
        }

        [Fact]
        public void RemotePc_CapturedRunEndingWithMovTime2_PlaysContinuouslyAtTrueSpeedThenIdles()
        {
            // Captured 0x00D sequence for a remote player: ~1.4s arrival cadence, but each position was sampled at the time
            // given by its movement counter (60 ticks/sec); the final update reports MovTime = 2 (stopped).
            var h = new RemotePcHarness();
            h.Send(136.05f, 103.94f, movTime: 2, general: true);

            (float X, float Z, ushort MovTime, float SecondsUntilNext)[] capture =
            {
                (139.41f, 104.48f, 40, 1.32f),
                (146.13f, 111.44f, 158, 1.37f),
                (146.05f, 117.66f, 232, 1.45f),
                (141.55f, 123.26f, 318, 1.39f),
                (133.49f, 124.19f, 418, 1.34f),
                (129.52f, 121.94f, 476, 1.48f),
                (128.73f, 119.80f, 2, 4.0f),
            };
            foreach (var (x, z, movTime, wait) in capture)
            {
                h.Send(x, z, movTime);
                h.Render(wait);
            }

            // The default playback delay is tuned to the Release server's 0.4 s updates (#359), so the first 1.3 s gap of this
            // Debug-server capture pauses once; from the second update on the cadence is learned and the run is continuous.
            h.AssertContinuousTravel(after: 1000.0 + capture[0].SecondsUntilNext);

            // Before playback starts moving the character it stays idle: no running in place while the move is buffered
            int firstMove = h.Frames.FindIndex(f => f.Translating);
            for (int i = 0; i < firstMove; i++)
            {
                Assert.Equal(Gordian.Core.Animation.AnimationCategory.Idle, h.Frames[i].Animation);
            }

            // A move from rest starts StartLeadIntervals update intervals sooner than the default playback delay: the player really
            // began 40 ticks (0.67s) before the first packet arrived, which is more than that start delay, so it moves at once
            double startDelay = WorldEntity.DefaultPlaybackDelaySeconds - (WorldEntity.StartLeadIntervals * WorldEntity.DefaultUpdateIntervalSeconds);
            double firstMoveAfterArrival = h.Frames[firstMove].Time - 1000.0;
            Assert.InRange(firstMoveAfterArrival, 0.0, Math.Max(0.0, startDelay - (40 / 60.0)) + 0.05);

            // Playback speed stays close to the true 5 yalms/sec run speed (no sprint-then-wait segments)
            for (int i = 1; i < h.Frames.Count; i++)
            {
                if (!h.Frames[i].Translating) continue;
                float speed = Vector3.Distance(h.Frames[i].Position, h.Frames[i - 1].Position) * 60f;
                Assert.InRange(speed, 0f, 6.5f);
            }

            Assert.Equal(new Vector3(128.73f, 0f, 119.80f), h.Pc.Position);
            Assert.Equal(0, h.Pc.Speed);
            Assert.Equal(Gordian.Core.Animation.AnimationCategory.Idle,
                Gordian.Engine.Animation.AnimationStateClassifier.Classify(h.Pc, isEngaged: false, isLocalPlayer: false));
        }

        [Fact]
        public void RemotePc_StatusUpdateMidRun_DoesNotSnapPosition()
        {
            var h = new RemotePcHarness();
            h.Send(0f, 0f, movTime: 2, general: true);

            h.Send(5.0f, 0f, movTime: 60);
            h.Render(2.0f);
            float before = h.Pc.Position.X;

            // Same position again with an unchanged move counter (e.g. an HP/status refresh)
            h.Send(5.0f, 0f, movTime: 60, general: true);
            h.Render(1.0f / 60.0f);

            Assert.True(h.Pc.Position.X - before < 0.2f, $"snapped from {before} to {h.Pc.Position.X}");
        }

        [Fact]
        public void RemotePc_LargeJump_SnapsInsteadOfRunning()
        {
            var h = new RemotePcHarness();
            h.Send(0f, 0f, movTime: 2, general: true);

            h.Send(80.0f, 0f, movTime: 2);
            h.Render(1.0f / 60.0f);

            Assert.Equal(80.0f, h.Pc.Position.X);
        }

        [Fact]
        public void MapSchedulor_QueuesTheZoneRoutineForTheViewport()
        {
            // LandSandBoat's Alzadaal zone-in: entityVisualPacket('1pa1') with no entity (both actors 0).
            var world = new WorldState { CurrentZoneId = 72 };
            var dispatcher = new PacketDispatcher();
            new EntityPacketModule(world, new LocalPlayerState(), (_, _) => Task.CompletedTask).Register(dispatcher);

            byte[] payload = new byte[16];
            Encoding.ASCII.GetBytes("1pa1").CopyTo(payload, 8);
            dispatcher.Dispatch(new PacketHeader(0x039, 20, 1), payload);

            var decoded = new S2C_0x039_MapSchedulor(payload);
            Assert.True(decoded.IsValid);
            Assert.Equal("1pa1", decoded.Routine);
            Assert.Equal(0u, decoded.CasterServerId);

            var taken = new List<MapSchedulerRequest>();
            world.TakeMapSchedulers(72, taken);
            Assert.Equal(new[] { new MapSchedulerRequest(72, "1pa1", 0, 0) }, taken);
            taken.Clear();
            world.TakeMapSchedulers(72, taken);
            Assert.Empty(taken); // taken once
        }

        [Fact]
        public void MapSchedulers_WaitForTheirZone_AndAZoneChangeDropsThem()
        {
            var world = new WorldState { CurrentZoneId = 72 };
            world.PostMapScheduler("1pb1", 0, 0);
            var taken = new List<MapSchedulerRequest>();

            world.TakeMapSchedulers(4, taken); // the viewport still shows another zone: kept for 72
            Assert.Empty(taken);
            world.TakeMapSchedulers(72, taken);
            Assert.Single(taken);

            world.PostMapScheduler("2pb1", 0, 0);
            world.CurrentZoneId = 4;
            taken.Clear();
            world.TakeMapSchedulers(72, taken);
            Assert.Empty(taken);
        }
    }
}
