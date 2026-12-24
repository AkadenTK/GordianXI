// src/Gordian.App/Graphics/GlowSights.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// The share of its source the eye last saw of each light glow (#1575), and which glows need their rays cast again.
    /// Every particle has its own: a flame's or a smoke column's sit yalms apart, and one can be behind a wall while the
    /// next is not. Used on the render thread only; the rays themselves are cast elsewhere.
    /// </summary>
    internal sealed class GlowSights
    {
        /// <summary>How far (yalms, chosen) the eye or a light moves before its glow's rays are cast again.</summary>
        internal const float RecastDistance = 0.05f;

        /// <summary>How old (seconds, chosen) a cast gets with nothing moved: a door or lift may have. One with a
        /// character on its way is cast again each time.</summary>
        internal const double RecastSeconds = 0.25;

        /// <summary>
        /// The least time (seconds, chosen) between two casts, so a high frame rate costs no more than about 60 a second: a little
        /// under a 60 fps frame, or such a window would cast every second frame only.
        /// </summary>
        internal const double CastSeconds = 0.9 / 60.0;

        /// <summary>How long (seconds, chosen) to wait after a cast that failed.</summary>
        internal const double RetrySeconds = 1.0;

        /// <summary>How long (seconds, chosen) a glow no longer drawn is remembered: most are particles that have died.</summary>
        internal const double ForgetSeconds = 5.0;

        /// <summary>One drawn glow: its particle (or static layer) and which of the particle's copies.</summary>
        internal readonly record struct Glow(object Source, int Copy);

        /// <summary>A glow's last cast: the share of its source seen, from where, when (<see cref="Stopwatch"/> ticks), and whether a character was on the way.</summary>
        internal readonly record struct Sight(float Seen, Vector3 Eye, Vector3 Source, long Time, bool BodyOnWay = false);

        /// <summary>One cast to make, for the glows of one emitter that share a place and size.</summary>
        internal sealed record Cast(object Owner, Vector3 Source, float Size, List<Glow> Glows, bool BodyOnWay = false);

        private readonly Dictionary<Glow, Sight> _sights = new();

        /// <summary>
        /// The last share seen of any glow of each emitter or layer: what its next particle starts from. Held weakly, as a
        /// model's or an event's emitters go with it.
        /// </summary>
        private readonly ConditionalWeakTable<object, StrongBox<float>> _ownerShares = new();

        /// <summary>The glows drawn, or held back, since the last casts were listed.</summary>
        private readonly Dictionary<Glow, (object Owner, Vector3 Source, float Size)> _wanted = new();

        internal int Count => _sights.Count;

        /// <summary>
        /// The share (0 to 1) the eye sees of a glow's source, which is asked for again. A glow not cast yet takes the last
        /// share of its <paramref name="owner"/> (its emitter, or itself for a static layer), 0 when that has none.
        /// </summary>
        internal float Share(object owner, Glow glow, Vector3 source, float size)
        {
            _wanted[glow] = (owner, source, size);
            return _sights.TryGetValue(glow, out var sight) ? sight.Seen : _ownerShares.TryGetValue(owner, out var last) ? last.Value : 0f;
        }

        /// <summary>
        /// The casts the glows asked for since the last call need, seen from <paramref name="eye"/>.
        /// <paramref name="bodyOnWay"/> says whether a character stands near the way to a light (its place and size).
        /// </summary>
        internal List<Cast> NextCasts(Vector3 eye, long now, Func<Vector3, float, bool>? bodyOnWay = null)
        {
            foreach (var (glow, sight) in _sights)
            {
                if (Stopwatch.GetElapsedTime(sight.Time, now).TotalSeconds > ForgetSeconds) _sights.Remove(glow);
            }

            var casts = new List<Cast>();
            foreach (var (glow, (owner, source, size)) in _wanted)
            {
                // A character moves on: its glow is cast again while it is on the way, and once more after.
                bool body = bodyOnWay != null && bodyOnWay(source, size);
                if (_sights.TryGetValue(glow, out var last) && !body && !last.BodyOnWay && !NeedsCast(last, eye, source, now)) continue;
                var shared = casts.Find(c => ReferenceEquals(c.Owner, owner) && c.Size == size && Near(c.Source, source));
                if (shared != null) shared.Glows.Add(glow);
                else casts.Add(new Cast(owner, source, size, new List<Glow> { glow }, body));
            }
            _wanted.Clear();
            return casts;
        }

        /// <summary>Takes the result of a cast made from <paramref name="eye"/>.</summary>
        internal void Take(Cast cast, float seen, Vector3 eye, long time)
        {
            foreach (var glow in cast.Glows) _sights[glow] = new Sight(seen, eye, cast.Source, time, cast.BodyOnWay);
            _ownerShares.GetOrCreateValue(cast.Owner).Value = seen;
        }

        /// <summary>Whether the next cast may start, the last having begun at <paramref name="started"/>.</summary>
        internal static bool IsCastDue(long started, bool failed, long now) =>
            Stopwatch.GetElapsedTime(started, now).TotalSeconds >= (failed ? RetrySeconds : CastSeconds);

        internal void Clear()
        {
            _sights.Clear();
            _ownerShares.Clear();
            _wanted.Clear();
        }

        /// <summary>Whether a glow's rays must be cast again for this eye and source.</summary>
        internal static bool NeedsCast(in Sight last, Vector3 eye, Vector3 source, long now) =>
            !Near(last.Eye, eye) || !Near(last.Source, source)
            || Stopwatch.GetElapsedTime(last.Time, now).TotalSeconds > RecastSeconds;

        private static bool Near(Vector3 a, Vector3 b) => Vector3.DistanceSquared(a, b) <= RecastDistance * RecastDistance;
    }
}
