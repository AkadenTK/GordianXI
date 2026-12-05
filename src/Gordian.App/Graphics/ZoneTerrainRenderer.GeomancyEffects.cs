// src/Gordian.App/Graphics/ZoneTerrainRenderer.GeomancyEffects.cs
using System;
using System.Collections.Generic;
using System.Numerics;
using Gordian.Core.Resources;
using Gordian.Core.World;
using Gordian.Engine.Graphics;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// A geomancer's bubbles (#813). A luopan draws its Geo- bubble from its own model: its instance plays the model's
    /// bubble routine (<see cref="GeomancyModels.BubbleRoutine"/>) when it is made (<see cref="StartLuopanBubble"/>). An
    /// Indi- aura has no entity: each drawn player with one (<see cref="WorldEntity.GeoIndiAura"/>) runs the bubble of its
    /// element's model (<see cref="GeomancyModels.IndiAuraModelId"/>) at the player's feet, as if that model stood there
    /// unseen with the aura's size as its size class: its joint references resolve on its own skeleton, and it is drawn at
    /// the model's scale for that size (<see cref="Gordian.Core.Resources.Graphics.ActorEffectSet.SizeScaleFor"/>). When the
    /// aura goes or its element changes, the old bubble stops (<see cref="ActorEffectInstance.Stop"/>, as its model's
    /// <c>stop</c> stops its lasting generators) and the rest of its particles finish their lives on the player; a player who leaves takes the aura along at once.
    /// </summary>
    public sealed partial class ZoneTerrainRenderer
    {
        private sealed class IndiAura
        {
            public IndiAura(byte element, ActorEffectInstance instance)
            {
                Element = element;
                Instance = instance;
            }

            public byte Element { get; }

            public ActorEffectInstance Instance { get; }

            /// <summary>The scale it is drawn at, in world units: its model's for the aura's size (kept once it ends).</summary>
            public float Scale { get; set; } = 1f;
        }

        private readonly Dictionary<uint, IndiAura> _indiAuras = new();
        private readonly List<(uint ServerId, IndiAura Aura)> _endingIndiAuras = new();
        private readonly HashSet<uint> _liveIndiAuras = new();
        private readonly List<uint> _staleIndiAuras = new();

        /// <summary>Starts a luopan's bubble on its new effect instance; nothing for another model.</summary>
        private static void StartLuopanBubble(uint modelId, ActorEffectInstance instance)
        {
            if (GeomancyModels.IsBubbleModel(modelId)) instance.PlayChain(GeomancyModels.BubbleRoutine);
        }

        private void UpdateIndiAuras(ViewportCamera camera, ZoneEnvironmentSettings environment, IEnumerable<WorldEntity>? entities, ResourceManager? resourceManager, float deltaSeconds)
        {
            _liveIndiAuras.Clear();
            float frames = Math.Clamp(deltaSeconds, 0.0f, 0.25f) * 60.0f;
            float dayFraction = environment.TimeOfDayHours / 24.0f;
            Vector3 daylight = StrongestLight(environment);
            int dayOfWeek = CurrentDayOfWeek();
            int moonPhase = CurrentMoonPhaseIndex();
            if (EnableZoneEffects && entities != null && resourceManager != null && _entityRenderer != null)
            {
                foreach (var entity in entities)
                {
                    var aura = entity.GeoIndiAura;
                    if (!aura.IsUp || !entity.IsSpawned || !_entityRenderer.Draws(entity) ||
                        !_entityRenderer.ActorAnchors.TryGetValue(entity.ServerId, out var anchor)) continue;
                    var effects = resourceManager.GetActorEffects(GeomancyModels.IndiAuraModelId(aura.Element));
                    if (effects == null) continue;

                    if (!_indiAuras.TryGetValue(entity.ServerId, out var running) || running.Element != aura.Element || !ReferenceEquals(running.Instance.Effects, effects))
                    {
                        if (running != null) EndIndiAura(entity.ServerId, running);
                        running = new IndiAura(aura.Element, new ActorEffectInstance(effects, unchecked((int)entity.ServerId + aura.Element)));
                        running.Instance.PlayChain(GeomancyModels.BubbleRoutine);
                        _indiAuras[entity.ServerId] = running;
                        UploadActorEffectMeshes(effects);
                    }
                    // LandSandBoat widens it at once under Widened Compass (char_update.cpp), so the size is read every frame.
                    running.Scale = effects.SizeScaleFor(aura.Size);
                    _liveIndiAuras.Add(entity.ServerId);
                    UpdateIndiAura(running, anchor.ModelToWorld, camera, frames, dayFraction, daylight, dayOfWeek, moonPhase);
                }
            }

            _staleIndiAuras.Clear();
            foreach (var (serverId, running) in _indiAuras)
            {
                if (_liveIndiAuras.Contains(serverId)) continue;
                _staleIndiAuras.Add(serverId);
                // The aura ended on a player still drawn: the rest of its particles finish on them. A player who is gone takes them along.
                if (_entityRenderer != null && _entityRenderer.ActorAnchors.ContainsKey(serverId)) EndIndiAura(serverId, running);
            }
            foreach (uint serverId in _staleIndiAuras) _indiAuras.Remove(serverId);

            for (int i = _endingIndiAuras.Count - 1; i >= 0; i--)
            {
                var (serverId, ending) = _endingIndiAuras[i];
                if (_entityRenderer == null || !_entityRenderer.ActorAnchors.TryGetValue(serverId, out var anchor) || !ending.Instance.HasParticles)
                {
                    _endingIndiAuras.RemoveAt(i);
                    continue;
                }
                UpdateIndiAura(ending, anchor.ModelToWorld, camera, frames, dayFraction, daylight, dayOfWeek, moonPhase);
            }
        }

        /// <summary>Advances an aura in its own frame: the player's place and heading at the aura's scale.</summary>
        private static void UpdateIndiAura(IndiAura aura, in Matrix4x4 playerToWorld, ViewportCamera camera, float frames, float dayFraction, Vector3 daylight,
            int dayOfWeek, int moonPhase)
        {
            if (!Matrix4x4.Invert(RescaledAnchor(playerToWorld, aura.Scale), out var worldToModel)) return;
            aura.Instance.Update(frames, new ZoneParticleFrame(Vector3.Transform(camera.Position, worldToModel), dayFraction, daylight,
                Vector3.Normalize(Vector3.TransformNormal(camera.Forward, worldToModel)), dayOfWeek, moonPhase));
        }

        private void EndIndiAura(uint serverId, IndiAura aura)
        {
            aura.Instance.Stop();
            if (aura.Instance.HasParticles) _endingIndiAuras.Add((serverId, aura));
        }

        private int IndiAuraCount => _indiAuras.Count + _endingIndiAuras.Count;

        private void ClearIndiAuras()
        {
            _indiAuras.Clear();
            _endingIndiAuras.Clear();
        }

        /// <summary>Queues the live Indi- aura particles for the effect pass, placed as <see cref="AddActorEffectDraws"/> places a model's.</summary>
        private void AddIndiAuraDraws(ViewportCamera camera)
        {
            if (_entityRenderer == null) return;
            foreach (var (serverId, running) in _indiAuras) AddActorInstanceDraws(camera, serverId, running.Instance, running.Scale);
            foreach (var (serverId, ending) in _endingIndiAuras) AddActorInstanceDraws(camera, serverId, ending.Instance, ending.Scale);
        }
    }
}
