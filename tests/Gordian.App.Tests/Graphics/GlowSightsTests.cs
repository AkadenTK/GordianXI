// tests/Gordian.App.Tests/Graphics/GlowSightsTests.cs
using System;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using Gordian.App.Graphics;
using Xunit;
using Glow = Gordian.App.Graphics.GlowSights.Glow;

namespace Gordian.App.Tests.Graphics
{
    /// <summary>#1575: which light glows get their rays cast, and the share each is drawn at.</summary>
    public class GlowSightsTests
    {
        private const float Size = 0.2f;
        private static readonly Vector3 Eye = Vector3.Zero;
        private static readonly Vector3 Low = new(10f, 0f, 0f), High = new(10f, 3f, 0f);

        private readonly GlowSights _sights = new();
        private readonly object _emitter = new();
        private readonly Glow _first = new(new object(), 0), _second = new(new object(), 0);

        private static long At(double seconds) => (long)(seconds * Stopwatch.Frequency);

        /// <summary>Casts what is wanted at <paramref name="seconds"/>; only the light at <paramref name="visible"/> is seen.</summary>
        private int CastAll(Vector3 visible, double seconds)
        {
            var casts = _sights.NextCasts(Eye, At(seconds));
            foreach (var cast in casts) _sights.Take(cast, cast.Source == visible ? 1f : 0f, Eye, At(seconds));
            return casts.Count;
        }

        [Fact]
        public void ParticlesOfOneEmitter_HaveTheirOwnShares()
        {
            Assert.Equal(0f, _sights.Share(_emitter, _first, Low, Size));
            _sights.Share(_emitter, _second, High, Size);
            Assert.Equal(2, CastAll(visible: Low, 0));
            Assert.Equal(1f, _sights.Share(_emitter, _first, Low, Size));
            Assert.Equal(0f, _sights.Share(_emitter, _second, High, Size));
        }

        [Fact]
        public void CopiesOfOneParticle_HaveTheirOwnShares()
        {
            var copy = _first with { Copy = 1 };
            _sights.Share(_emitter, _first, Low, Size);
            _sights.Share(_emitter, copy, High, Size);
            CastAll(visible: High, 0);
            Assert.Equal(0f, _sights.Share(_emitter, _first, Low, Size));
            Assert.Equal(1f, _sights.Share(_emitter, copy, High, Size));
        }

        /// <summary>A passer-by is quicker than the wait for doors: the glow is cast every time one is there, and once after.</summary>
        [Fact]
        public void ACharacterOnTheWay_HasTheGlowCastEachTime()
        {
            bool there = true;
            int Next(double seconds)
            {
                _sights.Share(_emitter, _first, Low, Size);
                var casts = _sights.NextCasts(Eye, At(seconds), (_, _) => there);
                foreach (var cast in casts) _sights.Take(cast, 0f, Eye, At(seconds));
                return casts.Count;
            }

            Assert.Equal(1, Next(0));
            Assert.Equal(1, Next(0.02));
            there = false;
            Assert.Equal(1, Next(0.04));
            Assert.Equal(0, Next(0.06));
        }

        [Fact]
        public void ParticlesOfOneEmitterInOnePlace_ShareACast()
        {
            _sights.Share(_emitter, _first, Low, Size);
            _sights.Share(_emitter, _second, Low, Size);
            _sights.Share(new object(), new Glow(new object(), 0), Low, Size);
            Assert.Equal(2, CastAll(visible: Low, 0));
            Assert.Equal(1f, _sights.Share(_emitter, _first, Low, Size));
            Assert.Equal(1f, _sights.Share(_emitter, _second, Low, Size));
        }

        [Fact]
        public void ANewParticle_StartsFromItsEmittersLastShare()
        {
            _sights.Share(_emitter, _first, Low, Size);
            CastAll(visible: Low, 0);
            Assert.Equal(1f, _sights.Share(_emitter, _second, High, Size));
            Assert.Equal(0f, _sights.Share(new object(), new Glow(new object(), 0), High, Size));
        }

        [Fact]
        public void AGlowNoLongerDrawn_IsForgotten()
        {
            _sights.Share(_emitter, _first, Low, Size);
            CastAll(visible: Low, 0);
            Assert.Empty(_sights.NextCasts(Eye, At(GlowSights.ForgetSeconds - 1)));
            Assert.Equal(1, _sights.Count);
            Assert.Empty(_sights.NextCasts(Eye, At(GlowSights.ForgetSeconds + 1)));
            Assert.Equal(0, _sights.Count);
        }

        /// <summary>A model's emitters go when it does, so its glows must not keep them.</summary>
        [Fact]
        public void AnEmitterThatIsGone_IsNotKept()
        {
            var emitter = CastOneOfItsOwn();
            _sights.NextCasts(Eye, At(GlowSights.ForgetSeconds + 1));
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.False(emitter.IsAlive);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private WeakReference CastOneOfItsOwn()
        {
            var emitter = new object();
            _sights.Share(emitter, _first, Low, Size);
            CastAll(visible: Low, 0);
            return new WeakReference(emitter);
        }

        /// <summary>The rays are cast again once the eye or the light has moved, or the cast is old (a door may have opened).</summary>
        [Theory]
        [InlineData(0f, 0f, 0.1, false)]
        [InlineData(0.2f, 0f, 0.1, true)]
        [InlineData(0f, 0.2f, 0.1, true)]
        [InlineData(0f, 0f, 0.5, true)]
        public void AGlow_IsCastAgainWhenTheEyeOrLightMovedOrTheCastIsOld(float eyeMoved, float lightMoved, double seconds, bool expected)
        {
            _sights.Share(_emitter, _first, Low, Size);
            CastAll(visible: Low, 0);
            _sights.Share(_emitter, _first, Low + new Vector3(0f, lightMoved, 0f), Size);
            Assert.Equal(expected ? 1 : 0, _sights.NextCasts(Eye + new Vector3(eyeMoved, 0f, 0f), At(seconds)).Count);
        }

        /// <summary>Casts start at most about 60 times a second, every frame at 60 fps, and a failed one waits a second.</summary>
        [Theory]
        [InlineData(1 / 60.0, false, true)]
        [InlineData(1 / 144.0, false, false)]
        [InlineData(0.5, true, false)]
        [InlineData(1.1, true, true)]
        public void Casts_AreSpacedOut(double seconds, bool failed, bool expected) =>
            Assert.Equal(expected, GlowSights.IsCastDue(At(10), failed, At(10 + seconds)));
    }
}
