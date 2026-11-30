// tests/Gordian.Core.Tests/Audio/SharedHitRoutinesTests.cs
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources;
using Gordian.Core.Resources.Graphics;
using Xunit;

namespace Gordian.Core.Tests.Audio
{
    /// <summary>The shared <c>ROM/0/0</c> hit routines' conditionals and the sounds (#328) and effects (#699) they reach.</summary>
    public class SharedHitRoutinesTests
    {
        private const string GameDirectory = @"G:\Program Files (x86)\PlayOnline\SquareEnix\FINAL FANTASY XI";
        private readonly ITestOutputHelper _output;

        public SharedHitRoutinesTests(ITestOutputHelper output) => _output = output;

        private static byte[] Command(byte op, params byte[] body)
        {
            int size = 8 + body.Length;
            var bytes = new byte[size];
            bytes[0] = op;
            bytes[1] = (byte)(size / 4);
            body.CopyTo(bytes, 8);
            return bytes;
        }

        private static byte[] Name(string name) => [.. System.Text.Encoding.ASCII.GetBytes(name.PadRight(4, '\0')), 0, 0, 0, 0];
        private static byte[] PushRegister(int register) => Command(0x6B, 0x1C, 0, 3, 0, (byte)register, 0, 0, 0);
        private static byte[] PushConstant(int value) => Command(0x6B, 0x1C, 0, 1, 0, (byte)value, 0, 0, 0);
        private static byte[] Operator(int op) => Command(0x6B, (byte)op, 0, 0, 0);

        private static byte[] Routine(params byte[][] commands)
        {
            var body = commands.SelectMany(c => c).Concat(new byte[8]).ToArray();
            var payload = new byte[0x20 + body.Length];
            System.BitConverter.GetBytes(0x20 + 16).CopyTo(payload, 0x14);
            body.CopyTo(payload, 0x20);
            return payload;
        }

        /// <summary>
        /// if (r28 == 1) { sound a } else { if (r2B &amp; 2) { generator b } }, as <c>dam0</c> / <c>crtl</c> are built; links followed.
        /// </summary>
        [Fact]
        public void Conditionals_PickTheBranch_ByTheResultFields()
        {
            var routines = new Dictionary<string, byte[]>
            {
                ["dada"] = Routine(Command(0x03, Name("pick"))),
                ["pick"] = Routine(
                    Command(0x69, 0, 0, 0, 0),
                    PushRegister(0x28), PushConstant(1), Operator(0x0C), Command(0x64, 0, 0, 0, 0),
                    Command(0x69, 0, 0, 0, 0), Command(0x0A, Name("snda")), Command(0x6A, 0, 0, 0, 0),
                    Command(0x67, 0, 0, 0, 0),
                    Command(0x69, 0, 0, 0, 0),
                    PushRegister(0x2B), PushConstant(2), Operator(0x11), Command(0x64, 0, 0, 0, 0),
                    Command(0x69, 0, 0, 0, 0), Command(0x02, Name("genb")), Command(0x6A, 0, 0, 0, 0),
                    Command(0x6A, 0, 0, 0, 0),
                    Command(0x6A, 0, 0, 0, 0))
            };
            var shared = SharedHitRoutines.FromPayloads(routines, n => n == "snda" ? 100 : 0, n => n == "genb" ? 200 : 0);

            Assert.Equal([100], shared.HitSounds(ActionCategory.BasicAttack, new CombatActionResult { Resolution = ActionResolution.Miss }));
            Assert.Equal([200], shared.HitSounds(ActionCategory.BasicAttack, new CombatActionResult { Resolution = ActionResolution.Hit, Info = 3 }));
            Assert.Empty(shared.HitSounds(ActionCategory.BasicAttack, new CombatActionResult { Resolution = ActionResolution.Hit, Info = 1 }));
        }

        /// <summary>
        /// #699: a hit's shared effects are the routines that spawn particle generators and choose nothing, chosen by the
        /// result: the critical hit's <c>crit</c> (not the sound-only <c>csnd</c>, nor <c>none</c>, which spawns nothing),
        /// the spikes' <c>sb00</c> on the target (op 0x09), once (not its nested <c>hitx</c> again); a ranged hit's
        /// <c>ldad</c> reaches the same <c>crit</c>.
        /// </summary>
        [Fact]
        public void HitEffects_AreThePlainGeneratorRoutines_TheResultReaches()
        {
            byte[] IfRegister(int register, int value, params byte[][] then) => [
                .. PushRegister(register), .. PushConstant(value), .. Operator(0x0C), .. Command(0x64, 0, 0, 0, 0),
                .. Command(0x69, 0, 0, 0, 0), .. then.SelectMany(c => c), .. Command(0x6A, 0, 0, 0, 0)];
            var routines = new Dictionary<string, byte[]>
            {
                ["dada"] = Routine(Command(0x03, Name("none")), Command(0x03, Name("pick")), Command(0x03, Name("dam0"))),
                ["ldad"] = Routine(Command(0x03, Name("pick"))),
                ["none"] = Routine(Command(0x20, 0, 0, 0, 0)),
                ["pick"] = Routine(Command(0x69, 0, 0, 0, 0), IfRegister(0x2B, 2, Command(0x03, Name("crit")), Command(0x03, Name("csnd"))), Command(0x6A, 0, 0, 0, 0)),
                ["crit"] = Routine(Command(0x02, Name("g290"))),
                ["csnd"] = Routine(Command(0x02, Name("g29s"))),
                ["dam0"] = Routine(Command(0x69, 0, 0, 0, 0), IfRegister(0x33, 1, Command(0x09, Name("sb00"))), Command(0x6A, 0, 0, 0, 0)),
                ["sb00"] = Routine(Command(0x02, Name("gs00")), Command(0x03, Name("hitx"))),
                ["hitx"] = Routine(Command(0x02, Name("g030"))),
            };
            var shared = SharedHitRoutines.FromPayloads(routines, _ => 0, n => n == "g29s" ? 5031 : 0);

            Assert.Empty(shared.HitEffects(ActionCategory.BasicAttack, new CombatActionResult { Resolution = ActionResolution.Hit }));
            Assert.Equal([new SharedHitEffect("crit", false)],
                shared.HitEffects(ActionCategory.BasicAttack, new CombatActionResult { Resolution = ActionResolution.Hit, Info = 2 }));
            Assert.Equal([new SharedHitEffect("sb00", true)],
                shared.HitEffects(ActionCategory.BasicAttack, new CombatActionResult { Resolution = ActionResolution.Hit, HasReaction = true, ReactionKind = ActionReactKind.BlazeSpikes }));
            Assert.Equal([new SharedHitEffect("crit", false)],
                shared.HitEffects(ActionCategory.RangedFinish, new CombatActionResult { Resolution = ActionResolution.Hit, Info = 2 }));
            Assert.Equal([5031], shared.HitSounds(ActionCategory.RangedFinish, new CombatActionResult { Resolution = ActionResolution.Hit, Info = 2 }));
            Assert.Empty(shared.HitEffects(ActionCategory.MagicFinish, new CombatActionResult { Resolution = ActionResolution.Hit, Info = 2 }));
        }

        /// <summary>
        /// The target's reaction routine by the hit routine's choice (retail <c>dam0</c> / <c>daml</c>, #699): a ranged hit
        /// picks <c>ldam</c>; a miss and a spell's result pick none.
        /// </summary>
        [Theory]
        [InlineData(ActionCategory.BasicAttack, ActionResolution.Hit, "damg")]
        [InlineData(ActionCategory.BasicAttack, ActionResolution.Guard, "gurd")]
        [InlineData(ActionCategory.BasicAttack, ActionResolution.Parry, "pary")]
        [InlineData(ActionCategory.BasicAttack, ActionResolution.Block, "gur1")]
        [InlineData(ActionCategory.BasicAttack, ActionResolution.Miss, null)]
        [InlineData(ActionCategory.None, ActionResolution.Hit, "damg")]
        [InlineData(ActionCategory.RangedFinish, ActionResolution.Hit, "ldam")]
        [InlineData(ActionCategory.RangedFinish, ActionResolution.Parry, "pary")]
        [InlineData(ActionCategory.RangedFinish, ActionResolution.Block, null)]
        [InlineData(ActionCategory.MagicFinish, ActionResolution.Hit, null)]
        public void ReactionRoutine_ByCategoryAndResolution(ActionCategory category, ActionResolution resolution, string? expected) =>
            Assert.Equal(expected, SharedHitRoutines.ReactionRoutine(category, resolution));

        /// <summary>
        /// On the retail file: a normal hit reaches no shared sound (<c>atpr</c>'s <c>wapr</c> has none), a critical hit its
        /// <c>crtl</c> sounds, an Enfire additional effect <c>hit3</c>'s, Blaze Spikes <c>sb00</c>'s (5045).
        /// </summary>
        [Fact]
        public void Retail_SoundsByResult()
        {
            if (!Directory.Exists(GameDirectory)) return;
            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();
            var shared = SharedHitRoutines.Parse(rm.LoadDatBytes(Path.Combine("ROM", "0", "0.DAT"))!);
            Assert.True(shared.HasRoutine("dada"));

            var plain = shared.HitSounds(ActionCategory.BasicAttack, new CombatActionResult { Resolution = ActionResolution.Hit });
            var critical = shared.HitSounds(ActionCategory.BasicAttack, new CombatActionResult { Resolution = ActionResolution.Hit, Info = 2 });
            var enfire = shared.HitSounds(ActionCategory.BasicAttack, new CombatActionResult { Resolution = ActionResolution.Hit, HasProc = true, ProcKind = (ActionProcAddEffect)1 });
            var spikes = shared.HitSounds(ActionCategory.BasicAttack, new CombatActionResult { Resolution = ActionResolution.Hit, HasReaction = true, ReactionKind = ActionReactKind.BlazeSpikes });
            _output.WriteLine($"plain [{string.Join(",", plain)}] critical [{string.Join(",", critical)}] enfire [{string.Join(",", enfire)}] spikes [{string.Join(",", spikes)}]");

            Assert.Empty(plain);
            Assert.NotEmpty(critical);
            Assert.NotEmpty(enfire);
            Assert.Contains(5045, spikes);
            Assert.Empty(shared.HitSounds(ActionCategory.BasicAttack, new CombatActionResult { Resolution = ActionResolution.Miss }));
        }

        /// <summary>
        /// On the retail file (#699, read 2026-11-29): a normal hit starts no shared effect, a critical hit <c>hi29</c>,
        /// Enfire <c>hit3</c>, Blaze Spikes <c>sb00</c> on the target; a ranged critical hit <c>hi29</c> too.
        /// </summary>
        [Fact]
        public void Retail_EffectsByResult()
        {
            if (!Directory.Exists(GameDirectory)) return;
            var rm = new ResourceManager(GameDirectory);
            rm.InitializeFileTable();
            var shared = SharedHitRoutines.Parse(rm.LoadDatBytes(Path.Combine("ROM", "0", "0.DAT"))!);
            var hit = new CombatActionResult { Resolution = ActionResolution.Hit };

            Assert.Empty(shared.HitEffects(ActionCategory.BasicAttack, hit));
            Assert.Equal([new SharedHitEffect("hi29", false)], shared.HitEffects(ActionCategory.BasicAttack, hit with { Info = 2 }));
            Assert.Equal([new SharedHitEffect("hit3", false)], shared.HitEffects(ActionCategory.BasicAttack, hit with { HasProc = true, ProcKind = (ActionProcAddEffect)1 }));
            Assert.Equal([new SharedHitEffect("sb00", true)], shared.HitEffects(ActionCategory.BasicAttack, hit with { HasReaction = true, ReactionKind = ActionReactKind.BlazeSpikes }));
            Assert.Equal([new SharedHitEffect("hi29", false)], shared.HitEffects(ActionCategory.RangedFinish, hit with { Info = 2 }));
        }
    }
}
