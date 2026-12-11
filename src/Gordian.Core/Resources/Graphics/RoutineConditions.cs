// src/Gordian.Core/Resources/Graphics/RoutineConditions.cs
using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace Gordian.Core.Resources.Graphics
{
    /// <summary>
    /// The if / else blocks of a Section 0x07 routine's command list, read where the effect and motion routines are decoded
    /// (#888), with the op layout <see cref="SharedHitRoutines"/> reads for the shared hit routines (#328): 0x69 opens a
    /// block and 0x6A closes it; 0x64 (if) pops a condition and makes the next block run only when it holds, 0x67 (else)
    /// makes the next block run only when the if before it did not; 0x6B pushes a register (16 bytes, kind 3) or a
    /// constant (kind 1), or applies an operator (12 bytes, <see cref="SharedHitRoutines.Apply"/>). Most registers are the
    /// S2C 0x028 result's fields, known only when a result plays, so they are not evaluated here. The monster ready routine
    /// <c>nrm0</c> of <c>ROM/0/0</c> (which a model's <c>cate</c> starts through <c>nerm</c>) reads
    /// <c>{ if (r[0x3D] == 0) { nm00 } else { if (r[0x3D] == 1) { nm10 } else { nm00 } } }</c>: <c>nm00</c> starts the
    /// red streaks, orange sparks and low rumble (<c>gnm0</c>, <c>gnm1</c>, <c>sgnm</c>), <c>nm10</c> nothing. About 1,500
    /// routines of the presentation files carry them, nearly all <c>pip0</c> testing register 0x2B (the result's <c>info</c>)
    /// against 0-7 (scan of the retail DATs, 2026-12-11).
    /// <para>
    /// Only the registers in <see cref="KnownRegisters"/> are evaluated. A condition on any other one keeps both of its
    /// branches, as GordianXI played them before.
    /// </para>
    /// </summary>
    internal static class RoutineConditions
    {
        private const byte OpIf = 0x64;
        private const byte OpElse = 0x67;
        private const byte OpOpen = 0x69;
        private const byte OpClose = 0x6A;
        private const byte OpPush = 0x6B;
        private const ushort PushOperand = 0x1C;
        private const ushort OperandRegister = 3;
        private const ushort OperandConstant = 1;

        /// <summary>
        /// The registers whose value does not depend on the result. 0x3D, which picks the monster ready effect of
        /// <c>nrm0</c>, reads 1 (its empty <c>nm10</c>): filmed on LandSandBoat (West Sarutabaruta, 2026-12-11, the camera rig), retail draws no
        /// streaks round a goblin readying Goblin Rush or Garuda and Carbuncle readying a blood pact, where GordianXI drew
        /// <c>nm00</c> for all three. PROVISIONAL: what the register holds was not found, and no case with it 0 was seen.
        /// </summary>
        internal static readonly IReadOnlyDictionary<uint, int> KnownRegisters = new Dictionary<uint, int> { [0x3D] = 1 };

        /// <summary>
        /// Which commands of the list from <paramref name="commandsOffset"/> (by position) lie in a branch that does not run,
        /// or null when every one runs. A block's 0x69 and 0x6A are marked as the block is, the other condition ops as the
        /// block they stand in.
        /// </summary>
        internal static bool[]? Skipped(ReadOnlySpan<byte> payload, int commandsOffset)
        {
            var ops = new List<(byte Op, int At)>();
            bool any = false;
            for (int p = commandsOffset; p >= 0 && p + 8 <= payload.Length;)
            {
                byte op = payload[p];
                if (op == 0x00) break;
                ops.Add((op, p));
                any |= op is OpIf or OpElse;
                p += Math.Max(1, BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(p + 1)) & 0x1F) * 4;
            }
            if (!any) return null;

            var skipped = new bool[ops.Count];
            var operands = new Stack<int?>();
            // Each open block: whether it runs, and the condition of the if that opened it (null: no if, or unknown).
            var blocks = new Stack<(bool Runs, bool? Condition, bool OpenedByIf)>();
            bool? pending = null;       // the branch the next block takes: true runs, false skips, null a plain block
            bool? pendingCondition = null;
            bool pendingIf = false;
            bool? lastIf = null;        // the condition of the if block that closed last, for an else after it
            bool lastWasIf = false;
            bool skippedAny = false;
            for (int i = 0; i < ops.Count; i++)
            {
                bool runs = blocks.Count == 0 || blocks.Peek().Runs;
                skipped[i] = !runs;
                skippedAny |= !runs;
                var (op, at) = ops[i];
                switch (op)
                {
                    case OpPush when at + 12 <= payload.Length:
                    {
                        ushort kind = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(at + 8));
                        if (kind == PushOperand && at + 16 <= payload.Length)
                        {
                            ushort source = BinaryPrimitives.ReadUInt16LittleEndian(payload.Slice(at + 10));
                            uint value = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(at + 12));
                            operands.Push(source switch
                            {
                                OperandConstant => (int)value,
                                OperandRegister when KnownRegisters.TryGetValue(value, out int known) => known,
                                _ => null,
                            });
                        }
                        else
                        {
                            int? b = operands.Count > 0 ? operands.Pop() : null;
                            int? a = operands.Count > 0 ? operands.Pop() : null;
                            uint operation = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(at + 8));
                            bool known = operation is 0x0C or 0x0F or 0x11 && a.HasValue && b.HasValue;
                            operands.Push(known ? SharedHitRoutines.Apply(operation, a!.Value, b!.Value) : null);
                        }
                        break;
                    }
                    case OpIf:
                    {
                        int? value = operands.Count > 0 ? operands.Pop() : null;
                        pendingCondition = value.HasValue ? value != 0 : null;
                        pending = pendingCondition ?? true;
                        pendingIf = true;
                        break;
                    }
                    case OpElse:
                        pendingCondition = null;
                        pending = lastWasIf && lastIf.HasValue ? !lastIf.Value : true;
                        pendingIf = false;
                        break;
                    case OpOpen:
                    {
                        bool opens = runs && (pending ?? true);
                        skipped[i] = !opens;
                        skippedAny |= !opens;
                        blocks.Push((opens, pendingCondition, pendingIf));
                        pending = null;
                        pendingCondition = null;
                        pendingIf = false;
                        break;
                    }
                    case OpClose when blocks.Count > 0:
                    {
                        var block = blocks.Pop();
                        lastIf = block.Condition;
                        lastWasIf = block.OpenedByIf;
                        break;
                    }
                }
            }
            return skippedAny ? skipped : null;
        }
    }
}
