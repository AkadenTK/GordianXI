// src/Gordian.Core/World/EntityDrawScale.cs
using Gordian.Core.Resources.Models;

namespace Gordian.Core.World
{
    /// <summary>
    /// The scale a character is drawn at, which its bump radius scales with too (#470): a player's build
    /// (<see cref="PlayerSizeScale"/>), a fixed model's <c>info</c> scale for its GraphSize (<see cref="EntityModel.SizeScaleFor"/>,
    /// #82 round 5), 1 for an NPC drawn from a race model or a model not built yet. The renderer and
    /// <see cref="Collision.EntityBumpCollision"/> both read it here, so a change to the rule (such as reading the race
    /// DATs' own <c>info</c> bytes, provisional in #470) reaches the body, its name plate, the first-person eye and the
    /// bump together.
    /// </summary>
    public static class EntityDrawScale
    {
        /// <summary>The scale <paramref name="entity"/> is drawn at before its model is known: a player's build, else 1.</summary>
        public static float Of(WorldEntity entity) => Of(entity, (ModelBody?)null);

        /// <summary>The scale <paramref name="entity"/> is drawn at with <paramref name="model"/>, or without one when null.</summary>
        public static float Of(WorldEntity entity, EntityModel? model) => Of(entity, model != null ? ModelBody.Of(model) : null);

        /// <summary>
        /// The scale <paramref name="entity"/> is drawn at with a model of body <paramref name="body"/> (the bump, which reads
        /// the body without building the model, #713), or without a model when null.
        /// </summary>
        public static float Of(WorldEntity entity, ModelBody? body) =>
            entity.Type == EntityType.Player ? PlayerSizeScale.For(entity.GraphSize)
            : body is { IsCharacter: false } fixedModel ? fixedModel.SizeScaleFor(entity.GraphSize)
            : 1f;
    }
}
