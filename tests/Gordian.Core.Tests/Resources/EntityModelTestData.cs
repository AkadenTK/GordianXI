// tests/Gordian.Core.Tests/Resources/EntityModelTestData.cs
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Threading;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Containers;
using Gordian.Core.Resources.Models;
using Gordian.Core.Resources.Tables;
using Gordian.Core.World;
using Gordian.Tests.Shared;

namespace Gordian.Core.Tests.Resources
{
    /// <summary>
    /// Skeletons shaped like the retail ones around reference 44, the body reach of the bump (#470), and model DATs that
    /// carry them, served to a <see cref="ModelBodyCache"/> the way an install serves them (#713): no renderer, no
    /// <see cref="ResourceManager"/>.
    /// </summary>
    internal static class EntityModelTestData
    {
        /// <summary>Joint 0's bind rotation on every retail model read for #470: a quarter turn about Y.</summary>
        private static readonly Quaternion RootRotation = new(0f, 0.7071068f, 0f, -0.7071068f);

        /// <summary>The retail monster size scales: <c>info</c> bytes 10-13.</summary>
        public static readonly byte[] MonsterScales = { 85, 100, 115, 140 };

        /// <summary>
        /// A skeleton whose reference 44 hangs on joint 0 at (0, 0, <paramref name="offsetZ"/>), with joint 0 translated
        /// <paramref name="rootZ"/> along its own Z: the shape of nearly every retail model's (Behemoth 404: -5 and -1.028).
        /// </summary>
        public static Skeleton BodySkeleton(float offsetZ, float rootZ = 0f)
        {
            var joints = new List<SkeletonJoint> { new SkeletonJoint(-1, RootRotation, new Vector3(0f, 0f, rootZ)) };
            return new Skeleton(joints, References(new JointReference(0, new Vector3(0f, 0f, offsetZ))));
        }

        /// <summary>45 references, the last one (index 44) <paramref name="body"/>, the others on joint 0 with no offset.</summary>
        public static List<JointReference> References(JointReference body)
        {
            var references = new List<JointReference>();
            for (int i = 0; i < Skeleton.BodyReferenceIndex; i++) references.Add(new JointReference(0, Vector3.Zero));
            references.Add(body);
            return references;
        }

        /// <summary>
        /// A monster DAT: a <see cref="BodySkeleton"/> of reach <paramref name="reach"/> and an <c>info</c> section with
        /// <paramref name="scales"/> (<see cref="MonsterScales"/> when null).
        /// </summary>
        public static byte[] MonsterDat(float reach, byte[]? scales = null) =>
            Concat(SkeletonSection(BodySkeleton(-reach)), InfoSection(scales ?? MonsterScales));

        /// <summary>The retail Tarutaru race DAT's <c>info</c> bytes 10-13 (ROM/46/93): small, medium, large and 0 (#717).</summary>
        public static readonly byte[] TarutaruScales = { 82, 87, 92, 0 };

        /// <summary>
        /// A race base DAT: a <see cref="BodySkeleton"/> of reach <paramref name="reach"/>, and an <c>info</c> section with
        /// <paramref name="scales"/> when given (the retail race DATs all carry one, #717).
        /// </summary>
        public static byte[] RaceDat(float reach, byte[]? scales = null) =>
            scales == null ? SkeletonSection(BodySkeleton(-reach)) : Concat(SkeletonSection(BodySkeleton(-reach)), InfoSection(scales));

        /// <summary>A part model's DAT (#608): no skeleton, an <c>init</c> routine naming <paramref name="baseModelId"/> (op 0x98).</summary>
        public static byte[] PartDat(uint baseModelId)
        {
            var command = MotionRoutineBuilder.Command(0x98, 3, 0, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(command.AsSpan(8), baseModelId);
            return Section("init", DatSectionType.EffectRoutine, MotionRoutineBuilder.Routine(0, command));
        }

        /// <summary>A Section 0x29 holding <paramref name="skeleton"/> as <c>SkeletonDecoder</c> reads it.</summary>
        public static byte[] SkeletonSection(Skeleton skeleton)
        {
            var payload = new List<byte> { 0, 0, (byte)skeleton.Joints.Count, 0 };
            for (int i = 0; i < skeleton.Joints.Count; i++)
            {
                var joint = skeleton.Joints[i];
                var bytes = new byte[30];
                bytes[0] = (byte)(joint.Parent < 0 ? i : joint.Parent);
                WriteFloats(bytes, 2, joint.Rotation.X, joint.Rotation.Y, joint.Rotation.Z, joint.Rotation.W);
                WriteFloats(bytes, 18, joint.Translation.X, joint.Translation.Y, joint.Translation.Z);
                payload.AddRange(bytes);
            }
            var count = new byte[4];
            BinaryPrimitives.WriteUInt16LittleEndian(count, (ushort)skeleton.References.Count);
            payload.AddRange(count);
            foreach (var reference in skeleton.References)
            {
                var bytes = new byte[26];
                BinaryPrimitives.WriteUInt16LittleEndian(bytes, reference.Index);
                WriteFloats(bytes, 14, reference.Offset.X, reference.Offset.Y, reference.Offset.Z);
                payload.AddRange(bytes);
            }
            return Section("skel", DatSectionType.Skeleton, payload.ToArray());
        }

        /// <summary>A Section 0x45 <c>info</c> whose bytes 10-13 are <paramref name="scales"/>.</summary>
        public static byte[] InfoSection(byte[] scales)
        {
            var payload = new byte[16];
            scales.CopyTo(payload, 10);
            return Section("info", DatSectionType.Info, payload);
        }

        /// <summary>One DAT section: the 16-byte header (name, type, size in 16-byte units) and the payload, padded.</summary>
        public static byte[] Section(string name, DatSectionType type, byte[] payload)
        {
            int units = (16 + payload.Length + 15) / 16;
            var section = new byte[units * 16];
            Encoding.ASCII.GetBytes(name.PadRight(4)).CopyTo(section, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(section.AsSpan(4), (uint)type | ((uint)units << 7));
            payload.CopyTo(section, 16);
            return section;
        }

        /// <summary>The sections one after another.</summary>
        public static byte[] Concat(params byte[][] sections)
        {
            var dat = new List<byte>();
            foreach (var section in sections) dat.AddRange(section);
            return dat.ToArray();
        }

        /// <summary>The grap table of a character of <paramref name="race"/>, face 1, no gear.</summary>
        public static ushort[] Look(CharacterRace race) => new ushort[] { (ushort)(((int)race << 8) | 1), 0, 0, 0, 0, 0, 0, 0, 0 };

        private static void WriteFloats(byte[] bytes, int offset, params float[] values)
        {
            for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(offset + (4 * i)), values[i]);
        }
    }

    /// <summary>
    /// An install's model DATs in memory, by monster model id and by race, behind a <see cref="ModelBodyCache"/> (#713).
    /// Counts each DAT read; <see cref="Gate"/>, when set, holds every read until it is opened.
    /// </summary>
    internal sealed class TestModelDats
    {
        private readonly Dictionary<int, byte[]> _byFileId = new();
        private readonly Dictionary<string, byte[]> _byPath = new(StringComparer.Ordinal);
        private int _reads;
        private int _asks;

        public TestModelDats()
        {
            Bodies = new ModelBodyCache(ReadFile, ReadPath);
        }

        public ModelBodyCache Bodies { get; }

        /// <summary>DAT reads finished so far.</summary>
        public int Reads => Volatile.Read(ref _reads);

        /// <summary>DAT reads started so far, finished or still held at <see cref="Gate"/>.</summary>
        public int Asks => Volatile.Read(ref _asks);

        /// <summary>Holds every read until set, when not null.</summary>
        public ManualResetEventSlim? Gate { get; set; }

        public TestModelDats Monster(uint modelId, byte[] dat)
        {
            _byFileId[CharacterEquipmentResolver.GetMonsterFileId(modelId)] = dat;
            return this;
        }

        public TestModelDats Race(CharacterRace race, float reach, byte[]? scales = null)
        {
            _byPath[CharacterEquipmentResolver.GetBaseSkeletonPath(race)] = EntityModelTestData.RaceDat(reach, scales);
            return this;
        }

        /// <summary>Asks for each entity's body and waits until every read has finished, as a few ticks would.</summary>
        public void ReadBodiesOf(params WorldEntity[] entities)
        {
            foreach (var entity in entities) Bodies.TryGet(entity, out _);
            WaitForReads();
            // A missing monster file falls back to the race look: its read starts on the next ask.
            foreach (var entity in entities) Bodies.TryGet(entity, out _);
            WaitForReads();
        }

        private void WaitForReads()
        {
            if (!Bodies.WhenReadsDone().Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Body reads did not finish in 10 s.");
        }

        /// <summary>Waits at <see cref="Gate"/>, failing rather than hanging when it is not opened (a read on the asking thread).</summary>
        private void Hold()
        {
            if (Gate != null && !Gate.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("A body read waited at the gate for 5 s.");
        }

        /// <summary>The DAT with <paramref name="fileId"/>, or null (counted as a read).</summary>
        public byte[]? ReadFile(int fileId)
        {
            Interlocked.Increment(ref _asks);
            Hold();
            Interlocked.Increment(ref _reads);
            return _byFileId.TryGetValue(fileId, out var dat) ? dat : null;
        }

        private byte[]? ReadPath(string path)
        {
            Interlocked.Increment(ref _asks);
            Hold();
            Interlocked.Increment(ref _reads);
            return _byPath.TryGetValue(path, out var dat) ? dat : null;
        }
    }
}
