// tests/Gordian.App.Tests/Graphics/ActorLightingTests.cs
using System.Numerics;
using Gordian.App.Graphics;
using Gordian.Engine.Graphics;
using Xunit;

namespace Gordian.App.Tests.Graphics
{
    public class ActorLightingTests
    {
        [Fact]
        public void From_DoublesTheModelAmbient_AndKeepsTheSunAndMoonAsConverted()
        {
            var environment = new ZoneEnvironmentSettings
            {
                SunDirection = Vector3.UnitY,
                ModelSunColor = new Vector3(0.88f, 0.87f, 0.77f),
                ModelMoonColor = new Vector3(0.60f, 0.63f, 0.87f),
                ModelAmbientColor = new Vector3(0.40f, 0.38f, 0.38f),
            };

            var lights = ActorLighting.From(environment);

            // #778: a doubled sun and moon drew the lit sides of actors 1.2-1.4x retail's and clipped bare skin pale.
            Assert.Equal(environment.ModelSunColor, lights.SunColor);
            Assert.Equal(environment.ModelMoonColor, lights.MoonColor);
            Assert.Equal(environment.ModelAmbientColor * ActorLighting.AmbientScale, lights.AmbientColor);
            Assert.Equal(Vector3.UnitY, lights.SunDirection);
        }
    }
}
