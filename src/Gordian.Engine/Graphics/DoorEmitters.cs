// src/Gordian.Engine/Graphics/DoorEmitters.cs
using System;
using System.Collections.Generic;
using Gordian.Core.Resources.Graphics;

namespace Gordian.Engine.Graphics
{
    /// <summary>
    /// The emitters of a zone's door-attached generators, one per door that starts them (#1476). Doors of one kind share
    /// one set of generators (Promyvion's 11 streams start those of <c>d_ho/door/_0g1/snwg</c>), so with one emitter each an
    /// open stream's ring would move to the next door that starts it and go out when any other is first seen closed.
    /// </summary>
    public sealed class DoorEmitters
    {
        private readonly Dictionary<(ZoneEmitterTemplate Template, uint Door), ZoneParticleEmitter> _emitters = new();
        private readonly Dictionary<ZoneEmitterTemplate, List<ZoneParticleEmitter>> _byTemplate = new(ReferenceEqualityComparer.Instance);

        /// <summary>Every emitter made so far.</summary>
        public IReadOnlyCollection<ZoneParticleEmitter> All => _emitters.Values;

        /// <summary>Whether a door has its emitter of a generator already.</summary>
        public bool Has(ZoneEmitterTemplate template, uint doorServerId) => _emitters.ContainsKey((template, doorServerId));

        /// <summary>Drops every emitter (the zone is shown again).</summary>
        public void Clear()
        {
            _emitters.Clear();
            _byTemplate.Clear();
        }

        /// <summary>Every door's emitter of a generator (empty when no door has started it).</summary>
        public IReadOnlyList<ZoneParticleEmitter> Of(ZoneEmitterTemplate template) =>
            _byTemplate.TryGetValue(template, out var emitters) ? emitters : Array.Empty<ZoneParticleEmitter>();

        /// <summary>
        /// The emitter of <paramref name="template"/> on the door <paramref name="doorServerId"/>, made on first use
        /// (<paramref name="created"/>); its children resolve to the same door's. An auto-running generator waits for a start
        /// and emits until it is killed, as the door's routines expect: <c>ki0s</c> puts out the ring <c>mar1</c> of a stream
        /// first seen closed.
        /// </summary>
        public ZoneParticleEmitter Get(ZoneEmitterTemplate template, uint doorServerId, out bool created)
        {
            ArgumentNullException.ThrowIfNull(template);
            created = !_emitters.TryGetValue((template, doorServerId), out var emitter);
            if (!created) return emitter!;
            emitter = new ZoneParticleEmitter(template, seed: HashCode.Combine(_emitters.Count, doorServerId))
            {
                StartsOnTrigger = true,
                ChildResolver = child => Get(child, doorServerId, out _)
            };
            _emitters[(template, doorServerId)] = emitter;
            if (!_byTemplate.TryGetValue(template, out var emitters)) _byTemplate[template] = emitters = new List<ZoneParticleEmitter>();
            emitters.Add(emitter);
            return emitter;
        }
    }
}
