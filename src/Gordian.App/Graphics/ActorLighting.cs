// src/Gordian.App/Graphics/ActorLighting.cs
using System.Numerics;
using Gordian.Engine.Graphics;

namespace Gordian.App.Graphics
{
    /// <summary>
    /// The lights an actor (character, NPC, monster) is drawn with: the 0x2F model lighting block's ambient scaled by
    /// <see cref="AmbientScale"/>, and its sun and moon as converted, with the block's direction.
    /// <para>
    /// The ambient is doubled because character meshes carry no vertex colours (we feed the neutral 0x80) while the client
    /// lights actors at full material strength: Windower captures in Bibiki Bay showed retail characters 2-3x brighter
    /// than the 0x80-scaled result, both at night outdoors (22:46: hair 154 vs 60, skin 73 vs 24) and in the entrance
    /// cave.
    /// </para>
    /// <para>
    /// The sun and moon are not doubled (#778). With them doubled, the sides of an actor facing the sun or moon were
    /// 1.2-1.4x retail's while the sides only the ambient reaches matched, and bright texels such as bare skin clipped
    /// to a pale yellow-white at dawn. Fitted on bare Hume F skin against the retail client at the same eye, aim and
    /// lens (West Sarutabaruta on LSB, 2026-12-03, noon, 06:20 in mist and 22:05, two angles each; lighting.md, "Actor
    /// sun and moon"): the directional light at 0.5x its doubled strength puts every skin quantile within about 5 % of
    /// retail's, where 0.55x and 0.6x stay high at night and lowering the cap alone leaves night untouched.
    /// </para>
    /// <para>
    /// The summed light is capped at <see cref="MaxLight"/> before the modulate-2x. The cap was 0.75 (an estimate) until
    /// #7's retail capture of two characters at Valkurm Dunes at noon (`7-noon-actors.png`, sunshine, 11:44) moved it to
    /// 0.9. With the sun no longer doubled the cap rarely binds: the #778 scenes give the same picture at 0.8, 0.9 or 1.
    /// </para>
    /// </summary>
    public readonly record struct ActorLighting(Vector3 SunDirection, Vector3 SunColor, Vector3 MoonColor, Vector3 AmbientColor)
    {
        /// <summary>The factor on the model ambient (character meshes are lit at full material strength, not the 0x80 we feed).</summary>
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
