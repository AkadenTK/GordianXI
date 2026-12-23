// src/Gordian.Core/Resources/Graphics/LiftRoutineDecoder.cs
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Gordian.Core.Resources.Containers;

namespace Gordian.Core.Resources.Graphics
{
    /// <summary>
    /// Reads how long a zone's lifts take between their stops from the Section 0x07 routines of each lift's directory (named
    /// after its <c>@</c> FourCC: Metalworks' <c>wt_b/even/@6l0</c>, Pso'Xja's <c>d_ga/lift/@090</c>). <c>mv01</c> takes the car
    /// from floor 0 to floor 1 and <c>mv10</c> back; <c>mv00</c> / <c>mv11</c> hold it at a floor. Op 0x1D is the move, over its
    /// duration in 60 Hz frames (<b>Beyond xi-tools:</b> read from the five retail zones with lifts, 2026-12-22, #1241):
    /// Metalworks and Palborough Mines 480, Davoi 200, Fort Ghelsba 400, Pso'Xja 480 or 720, the same both ways.
    /// Command layout as <see cref="EffectRoutineDecoder"/>; the floors are the Section 0x36 record's (xi-tools
    /// docs/zone/elevators.md, https://github.com/vekien/xi-tools).
    /// </summary>
    public static class LiftRoutineDecoder
    {
        /// <summary>The routine that takes a lift from its record's floor 0 to its floor 1.</summary>
        public const string ToFloor1 = "mv01";

        /// <summary>The routine that takes a lift from its record's floor 1 to its floor 0.</summary>
        public const string ToFloor0 = "mv10";

        private const byte OpEnd = 0x00;
        private const byte OpLiftMove = 0x1D;
        private const float FramesPerSecond = 60.0f;

        /// <summary>The seconds each lift of a zone model DAT takes between its stops, by lift id.</summary>
        public static Dictionary<string, float> ReadMoveSeconds(ReadOnlySpan<byte> datBytes)
        {
            var seconds = new Dictionary<string, float>(StringComparer.Ordinal);
            var directories = new Stack<string>();
            foreach (var header in DatSectionWalker.ReadHeaders(datBytes))
            {
                if (header.TypeCode == DatSectionType.Directory) directories.Push(header.DatId);
                else if (header.TypeCode == DatSectionType.End) directories.TryPop(out _);
                else if (header.TypeCode == DatSectionType.EffectRoutine && header.DatId is ToFloor1 or ToFloor0 &&
                         directories.TryPeek(out string? id) && id.StartsWith('@') &&
                         header.DataOffset + header.DataSizeBytes <= datBytes.Length)
                {
                    int frames = MoveFrames(datBytes.Slice(header.DataOffset, header.DataSizeBytes));
                    if (frames > 0) seconds.TryAdd(id, frames / FramesPerSecond);
                }
            }
            return seconds;
        }

        /// <summary>The duration of a routine's lift move in 60 Hz frames, 0 when it has none.</summary>
        internal static int MoveFrames(ReadOnlySpan<byte> payload)
        {
            if (payload.Length < 0x20) return 0;
            int p = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(0x14)) - DatSectionHeader.HeaderSize;
            while (p >= 0 && p + 8 <= payload.Length && payload[p] != OpEnd)
            {
                if (payload[p] == OpLiftMove) return BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(p + 6));
                p += Math.Max(1, BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(p + 1)) & 0x1F) * 4;
            }
            return 0;
        }
    }
}
