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
        private readonly HashSet<(ZoneEmitterTemplate Template, uint Door)> _autoStarted = new();
        /// <summary>The zone-placed emitters doors named, each with the last door that did.</summary>
        private readonly Dictionary<ZoneParticleEmitter, uint> _placed = new(ReferenceEqualityComparer.Instance);
        private readonly Action<ZoneEmitterTemplate, ZoneParticleEmitter>? _created;

        /// <summary><paramref name="created"/> hears of every emitter made, children included, before anything starts it.</summary>
        public DoorEmitters(Action<ZoneEmitterTemplate, ZoneParticleEmitter>? created = null) => _created = created;

        /// <summary>Every emitter made so far.</summary>
        public IReadOnlyCollection<ZoneParticleEmitter> All => _emitters.Values;

        /// <summary>
        /// Whether an auto-running generator is still to start on a door: true once. Its emitter may be there already, as
        /// another generator's child.
        /// </summary>
        public bool FirstAutoStart(ZoneEmitterTemplate template, uint doorServerId) => _autoStarted.Add((template, doorServerId));

        /// <summary>
        /// Notes a zone-placed emitter a door's routine names, which the zone has one of: <see cref="Clear()"/> kills it, and so
        /// does <see cref="Clear(uint, Action{ZoneParticleEmitter})"/> for the last door that named it. An auto-running one is the
        /// zone's own and stays.
        /// </summary>
        public void AddPlaced(ZoneParticleEmitter emitter, uint doorServerId)
        {
            ArgumentNullException.ThrowIfNull(emitter);
            if (!emitter.Template.Definition.AutoRun) _placed[emitter] = doorServerId;
        }

        /// <summary>
        /// Starts the doors over: drops every door's emitters and puts out the placed ones the doors started. A door that
        /// closed while out of sight plays <c>intc</c>, which need not name what <c>open</c> lit: Newton Movalpolos' door
        /// lights (<c>09b2</c>-<c>12b2</c>) are killed by <c>clos</c> alone.
        /// </summary>
        public void Clear()
        {
            foreach (var emitter in _placed.Keys) emitter.Kill();
            _placed.Clear();
            _emitters.Clear();
            _byTemplate.Clear();
            _autoStarted.Clear();
        }

        /// <summary>
        /// Starts one door over, as <see cref="Clear()"/> does all (its entity is back in range, #1577).
        /// <paramref name="removed"/> hears of each emitter dropped.
        /// </summary>
        public void Clear(uint doorServerId, Action<ZoneParticleEmitter>? removed = null)
        {
            foreach (var (emitter, door) in _placed)
            {
                if (door != doorServerId) continue;
                emitter.Kill();
                _placed.Remove(emitter);
            }
            foreach (var (key, emitter) in _emitters)
            {
                if (key.Door != doorServerId) continue;
                _emitters.Remove(key);
                _byTemplate[key.Template].Remove(emitter);
                removed?.Invoke(emitter);
            }
            _autoStarted.RemoveWhere(started => started.Door == doorServerId);
        }

        /// <summary>Every door's emitter of a generator (empty when no door has started it).</summary>
        public IReadOnlyList<ZoneParticleEmitter> Of(ZoneEmitterTemplate template) =>
            _byTemplate.TryGetValue(template, out var emitters) ? emitters : Array.Empty<ZoneParticleEmitter>();

        /// <summary>
        /// The emitter of <paramref name="template"/> on the door <paramref name="doorServerId"/>, made on first use
        /// with those of its children, which resolve to the same door's. An auto-running generator waits for a start
        /// and emits until it is killed, as the door's routines expect: <c>ki0s</c> puts out the ring <c>mar1</c> of a stream
        /// first seen closed.
        /// </summary>
        public ZoneParticleEmitter Get(ZoneEmitterTemplate template, uint doorServerId)
        {
            ArgumentNullException.ThrowIfNull(template);
            if (_emitters.TryGetValue((template, doorServerId), out var emitter)) return emitter;
            emitter = new ZoneParticleEmitter(template, seed: HashCode.Combine(_emitters.Count, doorServerId))
            {
                StartsOnTrigger = true,
                ChildResolver = child => Get(child, doorServerId)
            };
            _emitters[(template, doorServerId)] = emitter;
            if (!_byTemplate.TryGetValue(template, out var emitters)) _byTemplate[template] = emitters = new List<ZoneParticleEmitter>();
            emitters.Add(emitter);
            _created?.Invoke(template, emitter);
            foreach (var child in template.Children.Values) Get(child, doorServerId);
            return emitter;
        }
    }
}
