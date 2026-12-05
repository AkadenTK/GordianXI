// src/Gordian.Core/Resources/Graphics/SharedRoutineSounds.cs
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Models;

namespace Gordian.Core.Resources.Graphics
{
    /// <summary>
    /// The sounds of the shared effects file <c>ROM/0/0</c>'s routines, which the actors' chants and releases link (#804;
    /// <see cref="RoutineSoundCollector.CollectScene"/>, sound commands included), cached by name. Read from the retail data
    /// (Hume male base motion <c>ROM/27/82</c> and <c>ROM/0/0</c>, 2026-12-04):
    /// <list type="bullet">
    /// <item>the chants' circles start a sound generator whose 25-31 second one-shot plays through the cast:
    /// <c>cawh</c> (white) → <c>ner2</c> 5032, <c>cabk</c> (black) → <c>ner1</c> 5015, <c>casm</c> (summoning) →
    /// <c>ner4</c> 5037, <c>canj</c> (ninjutsu) → <c>sei5</c> 5036, <c>cabl</c> (blue) → <c>neao</c> 5050, <c>cafa</c>
    /// (Trust) → <c>nefa</c> 5061, the geomancy chants <c>lc10</c> / <c>lc11</c> → <c>negh</c> 5053 / <c>negc</c> 5055;
    /// the song chant <c>caso</c> → <c>ner5</c> has none;</item>
    /// <item>the releases kill it (<c>stwh</c>: op 0x1E on <c>gn2s</c>) and play their flash's: <c>shwh</c> → <c>eis4</c>
    /// 5017, <c>shbk</c> → <c>eis3</c> 5009, <c>shsm</c> → <c>eis2</c> 5016, <c>shnj</c> → <c>ner3</c> 5035, <c>shbl</c>
    /// → <c>shao</c> 5051 (a sound command), <c>shfa</c> → <c>eifa</c> 5062, <c>shso</c> → <c>eis6</c> 5038,
    /// <c>ls10</c> / <c>ls11</c> → <c>eigh</c> 5054 / <c>eigc</c> 5056 (sound commands);</item>
    /// <item>a weapon skill's <c>main</c> links <c>eis1</c> (5010).</item>
    /// </list>
    /// <b>Beyond xi-tools</b>, which documents the ops (docs/fx/effect_system.md) but not which routines carry the cast sounds.
    /// </summary>
    public sealed class SharedRoutineSounds
    {
        private readonly EventSceneResource _routines;
        private readonly ConcurrentDictionary<string, IReadOnlyList<RoutineSoundCue>> _cache = new(StringComparer.Ordinal);

        /// <param name="routines">The routines and sound pointers of <c>ROM/0/0</c>.</param>
        public SharedRoutineSounds(EventSceneResource routines) =>
            _routines = routines ?? throw new ArgumentNullException(nameof(routines));

        /// <summary>The sound id of shared sound pointer <paramref name="name"/> (#805: <c>sefl</c> 21001), or 0.</summary>
        public int Pointer(string name) => _routines.TryGetSound(name, out int id) ? id : 0;

        /// <summary>The sounds of shared routine <paramref name="routine"/> from its start, by tick; empty for none.</summary>
        public IReadOnlyList<RoutineSoundCue> Of(string routine) =>
            _cache.GetOrAdd(routine, static (name, routines) => RoutineSoundCollector.CollectScene(routines, name, commands: true, holdSustained: true), _routines);
    }
}
