// src/Gordian.App/Graphics/ActorLighting.cs
using System.Numerics;
using Gordian.Engine.Graphics;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// The lights an actor (character, NPC, monster) is drawn with: the 0x2F model lighting block's ambient scaled by
    /// <see cref="AmbientScale"/>, and its sun and moon as converted, with the block's direction.
    /// <para>
    /// The split is measured, not derived: the shader multiplies the ambient, sun and moon alike by the vertex colour
    /// (character meshes carry none; we feed the neutral 0x80), yet retail lights an actor's ambient at twice that and
    /// its sun and moon at their converted strength. Why the client treats them differently is not known.
    /// </para>
    /// <para>
    /// Ambient: Windower captures in Bibiki Bay showed retail characters 2-3x brighter than the 0x80-scaled result, both
    /// at night outdoors (22:46: hair 154 vs 60, skin 73 vs 24) and in the entrance cave, which led to doubling all
    /// three lights.
    /// </para>
    /// <para>
    /// Sun and moon (#778): doubled, the sides of an actor facing them were 1.2-1.4x retail's while the sides only the
    /// ambient reaches matched, and bright texels such as bare skin clipped to a pale yellow-white at dawn. Fitted on
    /// bare Hume F skin against the retail client at the same eye, aim and lens (West Sarutabaruta on LSB, 2026-12-03,
    /// noon, 06:20 in mist and 22:05, two angles each; lighting.md, "Actor sun and moon"): at their converted strength
    /// every skin quantile is within about 7 % of retail's, where 1.1x and 1.2x stay high at night and lowering the cap
    /// alone leaves night untouched. In Garlaige Citadel's dungeon light and Bibiki Bay's entrance cave skin is 1.04-1.05x
    /// retail's (lit sides 1.17-1.26x doubled). Lamp-lit rooms author a black model sun, so only their ambient lights
    /// actors and nothing changes there. The avatars' multiplier was not compared.
    /// </para>
    /// <para>
    /// The summed light is capped at <see cref="MaxLight"/> before the modulate-2x. The cap was 0.75 (an estimate) until
    /// #7's retail capture of two characters at Valkurm Dunes at noon (`7-noon-actors.png`, sunshine, 11:44) moved it to
    /// 0.9. With the sun and moon at their converted strength the cap rarely binds: the #778 scenes give the same
    /// picture at 0.8, 0.9 or 1.
    /// </para>
    /// </summary>
    public readonly record struct ActorLighting(Vector3 SunDirection, Vector3 SunColor, Vector3 MoonColor, Vector3 AmbientColor)
    {
        /// <summary>The factor on the model ambient, measured against retail (the sun and moon take none; see the class summary).</summary>
        public const float AmbientScale = 2.0f;

        /// <summary>Cap on an actor's summed light (vertex colour x lights) before the modulate-2x.</summary>
        public const float MaxLight = 0.9f;

        public static ActorLighting From(ZoneEnvironmentSettings environment) => new(
            environment.SunDirection,
            environment.ModelSunColor,
            environment.ModelMoonColor,
            environment.ModelAmbientColor * AmbientScale);

        public void ApplyTo(ref ZoneSceneUniform uniform)
        {
            uniform.SunDirection = new Vector4(SunDirection, 0.0f);
            uniform.SunColor = new Vector4(SunColor, 1.0f);
            uniform.MoonColor = new Vector4(MoonColor, 1.0f);
            uniform.AmbientColor = new Vector4(AmbientColor, 1.0f);
            uniform.WeatherParams = new Vector4(0.0f, 0.0f, MaxLight, 0.0f);
        }
    }
}
