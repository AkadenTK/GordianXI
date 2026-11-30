// tests/Gordian.Core.Tests/Shared/SharedHitRoutineBuilder.cs
using System.Linq;
using System.Text;

namespace Gordian.Tests.Shared
{
    /// <summary>
    /// Synthetic routines of the shared hit file <c>ROM/0/0</c> for <c>SharedHitRoutines.FromPayloads</c>: commands with a
    /// raw body, a name at +8, the 0x6B pushes and operators and an <c>if</c> block (#328, #699). Compiled into both test
    /// projects.
    /// </summary>
    internal static class SharedHitRoutineBuilder
    {
        /// <summary>A command: op, its size in dwords, then <paramref name="body"/> from +8.</summary>
        internal static byte[] Command(byte op, params byte[] body)
        {
            int size = 8 + body.Length;
            var bytes = new byte[size];
            bytes[0] = op;
            bytes[1] = (byte)(size / 4);
            body.CopyTo(bytes, 8);
            return bytes;
        }

        /// <summary>A four-character name and four zero bytes (a link's or generator's body).</summary>
        internal static byte[] Name(string name) => [.. Encoding.ASCII.GetBytes(name.PadRight(4, '\0')), 0, 0, 0, 0];

        /// <summary>A link, generator or sound command naming <paramref name="name"/>.</summary>
        internal static byte[] Named(byte op, string name) => Command(op, Name(name));

        internal static byte[] PushRegister(int register) => Command(0x6B, 0x1C, 0, 3, 0, (byte)register, 0, 0, 0);

        internal static byte[] PushConstant(int value) => Command(0x6B, 0x1C, 0, 1, 0, (byte)value, 0, 0, 0);

        internal static byte[] Operator(int op) => Command(0x6B, (byte)op, 0, 0, 0);

        internal static byte[] NestIn() => Command(0x69, 0, 0, 0, 0);

        internal static byte[] NestOut() => Command(0x6A, 0, 0, 0, 0);

        /// <summary>if (register == value) { then }, as <c>dam0</c> / <c>atpr</c> are built.</summary>
        internal static byte[] IfEqual(int register, int value, params byte[][] then) => [
            .. PushRegister(register), .. PushConstant(value), .. Operator(0x0C), .. Command(0x64, 0, 0, 0, 0),
            .. NestIn(), .. then.SelectMany(c => c), .. NestOut()];

        /// <summary>A routine's payload (after the section header), as <see cref="MotionRoutineBuilder.Routine"/> lays it out.</summary>
        internal static byte[] Routine(params byte[][] commands) => MotionRoutineBuilder.Routine(0, commands);
    }
}
