// src/Gordian.Core/Resources/Models/ModelBody.cs
using System;

namespace Gordian.Core.Resources.Models
{
    /// <summary>
    /// The parts of a character's model that size its body for the bump between characters (#470, #713): the skeleton's
    /// <see cref="Skeleton.BodyReach"/> (Section 0x29), the <c>info</c> render scales per size class (Section 0x45) and
    /// whether it is a race model. Read without meshes, textures or motions (<see cref="ModelBodyCache"/>), so a session
    /// with no viewport sizes characters as a drawn one does.
    /// </summary>
    /// <param name="Reach">How far skeleton reference 44 lies from the origin across the ground; null without one.</param>
    /// <param name="SizeScales">The <c>info</c> render scale for each size class (see <see cref="EntityModel.SizeScales"/>), or null.</param>
    /// <param name="IsCharacter">Whether the model is a race model (a player, or an NPC that looks like one) rather than a fixed one.</param>
    public readonly record struct ModelBody(float? Reach, float[]? SizeScales, bool IsCharacter)
    {
        /// <summary>The body of a built model.</summary>
        public static ModelBody Of(EntityModel model)
        {
            ArgumentNullException.ThrowIfNull(model);
            return new ModelBody(model.Skeleton?.BodyReach, model.SizeScales, model.IsCharacter);
        }

        /// <summary>The render scale for a size class: as <see cref="EntityModel.SizeScaleFor"/>.</summary>
        public float SizeScaleFor(byte graphSize) => EntityModel.SizeScaleFor(SizeScales, graphSize);
    }
}
