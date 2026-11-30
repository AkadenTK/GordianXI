// src/Gordian.Core/Resources/ModelBodyCache.cs
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
using Gordian.Core.Diagnostics;
using Gordian.Core.Resources.Models;
using Gordian.Core.Resources.Tables;
using Gordian.Core.World;

namespace Gordian.Core.Resources
{
    /// <summary>
    /// The body of every character's model for the bump between characters (#713): per monster-table model id and per race,
    /// its skeleton's reference 44 reach and its <c>info</c> scales (<see cref="ModelBody"/>), read straight from the DAT's
    /// 0x29 and 0x45 sections on a worker. It needs no built model, so a session with no viewport sizes characters as a
    /// drawn one does, and every character near the player is sized whether or not the camera sees it.
    /// <para>
    /// <see cref="TryGet"/> never reads or waits: the first ask for a model starts its read, and until it is done the
    /// caller takes its fallback. A model is read once; <see cref="Clear"/> drops the lot (a VFS reload,
    /// <c>ResourceManager.ClearCache</c>), and a read still running then is dropped with it.
    /// </para>
    /// </summary>
    public sealed class ModelBodyCache
    {
        private readonly Func<int, byte[]?> _datByFileId;
        private readonly Func<string, byte[]?> _datByPath;
        private readonly ConcurrentDictionary<uint, Lazy<Task<ModelBody?>>> _monsters = new();
        private readonly ConcurrentDictionary<CharacterRace, Lazy<Task<ModelBody?>>> _races = new();

        /// <param name="datByFileId">Reads a DAT by file id (monster-table models).</param>
        /// <param name="datByPath">Reads a DAT by its relative path (race base skeletons).</param>
        public ModelBodyCache(Func<int, byte[]?> datByFileId, Func<string, byte[]?> datByPath)
        {
            _datByFileId = datByFileId ?? throw new ArgumentNullException(nameof(datByFileId));
            _datByPath = datByPath ?? throw new ArgumentNullException(nameof(datByPath));
        }

        /// <summary>
        /// The body of the model <paramref name="entity"/> is drawn with, when it has been read. The model is picked as the
        /// renderer picks it (<c>ResourceManager.ResolveEntry</c>, which must change with this): a monster-table model id first, where an unregistered one
        /// (<see cref="CharacterEquipmentResolver.NoModelFileId"/>) has no model; a race model (the race of its look) for an
        /// entity without one or whose model file is missing. False while the read is running (started by this call if it
        /// had not been) or when there is no model.
        /// </summary>
        public bool TryGet(WorldEntity entity, out ModelBody body)
        {
            ArgumentNullException.ThrowIfNull(entity);
            body = default;
            uint modelId = entity.Appearance.ModelId;
            if (modelId > 0)
            {
                if (CharacterEquipmentResolver.GetMonsterFileId(modelId) == CharacterEquipmentResolver.NoModelFileId) return false;
                var monster = Read(_monsters, modelId);
                if (!monster.IsCompleted) return false;
                if (monster.Result is { } read)
                {
                    body = read;
                    return true;
                }
            }

            if (ResourceManager.CharacterLookKey.Of(entity) is not { } look) return false;
            var race = Read(_races, look.Race);
            if (!race.IsCompleted || race.Result is not { } raceBody) return false;
            body = raceBody;
            return true;
        }

        /// <summary>Drops every body read, so the next ask reads the DATs again.</summary>
        public void Clear()
        {
            _monsters.Clear();
            _races.Clear();
        }

        /// <summary>Completes when every read started so far has finished (tests).</summary>
        internal Task WhenReadsDone()
        {
            var reads = new List<Task>();
            foreach (var entry in _monsters.Values) reads.Add(entry.Value);
            foreach (var entry in _races.Values) reads.Add(entry.Value);
            return Task.WhenAll(reads);
        }

        private Task<ModelBody?> Read(ConcurrentDictionary<uint, Lazy<Task<ModelBody?>>> reads, uint modelId) =>
            Read(reads, modelId, static (cache, id) => ReadOrLog($"Monster_{id}", () => EntityModelLoader.ReadMonsterBody(id, cache._datByFileId)));

        private Task<ModelBody?> Read(ConcurrentDictionary<CharacterRace, Lazy<Task<ModelBody?>>> reads, CharacterRace race) =>
            Read(reads, race, static (cache, r) => ReadOrLog($"{r}_Base", () => EntityModelLoader.ReadRaceBody(r, cache._datByPath)));

        /// <summary>
        /// The read of <paramref name="key"/>'s body, started on a worker by the first ask; the lookup of one already asked
        /// for allocates nothing, since the tick asks for every character near the player.
        /// </summary>
        private Task<ModelBody?> Read<TKey>(ConcurrentDictionary<TKey, Lazy<Task<ModelBody?>>> reads, TKey key, Func<ModelBodyCache, TKey, ModelBody?> read)
            where TKey : notnull =>
            reads.TryGetValue(key, out var entry) ? entry.Value : StartRead(reads, key, read);

        /// <summary>Adds and starts the read of <paramref name="key"/>'s body (its own method, so only a miss builds the closures).</summary>
        private Task<ModelBody?> StartRead<TKey>(ConcurrentDictionary<TKey, Lazy<Task<ModelBody?>>> reads, TKey key, Func<ModelBodyCache, TKey, ModelBody?> read)
            where TKey : notnull =>
            reads.GetOrAdd(key, k => new Lazy<Task<ModelBody?>>(() => Task.Run(() => read(this, k)))).Value;

        /// <summary>Runs <paramref name="read"/>; a DAT that fails to decode counts as no model, as a failed build does.</summary>
        private static ModelBody? ReadOrLog(string label, Func<ModelBody?> read)
        {
            try
            {
                return read();
            }
            catch (Exception ex)
            {
                GordianLog.Warn(LogCategories.Res, $"Reading the body of {label} failed: {ex.GetType().Name}: {ex.Message}.");
                return null;
            }
        }
    }
}
