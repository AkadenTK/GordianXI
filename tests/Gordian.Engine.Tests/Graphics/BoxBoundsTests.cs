// tests/Gordian.Engine.Tests/Graphics/BoxBoundsTests.cs
using System;
using System.Numerics;
using Gordian.Engine.Graphics;
using Xunit;

namespace Gordian.Engine.Tests.Graphics
{
    /// <summary>Axis-aligned boxes moved by a transform (<see cref="BoxBounds"/>, #752), for entity and zone culling.</summary>
    public class BoxBoundsTests
    {
        private static void AssertNear(Vector3 expected, Vector3 actual)
        {
            Assert.Equal(expected.X, actual.X, 4);
            Assert.Equal(expected.Y, actual.Y, 4);
            Assert.Equal(expected.Z, actual.Z, 4);
        }

        [Fact]
        public void Transform_Identity_KeepsTheBox()
        {
            var (min, max) = BoxBounds.Transform(new Vector3(-1f, 2f, -3f), new Vector3(4f, 5f, 6f), Matrix4x4.Identity);

            Assert.Equal((new Vector3(-1f, 2f, -3f), new Vector3(4f, 5f, 6f)), (min, max));
        }

        [Fact]
        public void Transform_TurnedAndMoved_HoldsTheTurnedBox()
        {
            var turn = Matrix4x4.CreateRotationY(MathF.PI / 4f) * Matrix4x4.CreateTranslation(1f, 2f, 3f);

            var (min, max) = BoxBounds.Transform(new Vector3(-1f, 0f, -1f), new Vector3(1f, 1f, 1f), turn);

            float diagonal = MathF.Sqrt(2f);
            AssertNear(new Vector3(1f - diagonal, 2f, 3f - diagonal), min);
            AssertNear(new Vector3(1f + diagonal, 3f, 3f + diagonal), max);
        }

        [Theory]
        [InlineData(0.3f, 1f)]
        [InlineData(2.1f, -2.5f)]
        public void Transform_MatchesItsEightCorners(float angle, float scale)
        {
            var transform = Matrix4x4.CreateScale(scale, 1.5f, 0.5f) * Matrix4x4.CreateRotationX(angle) * Matrix4x4.CreateRotationY(angle * 2f)
                * Matrix4x4.CreateTranslation(-4f, 7f, 2f);
            Vector3 min = new(-1f, -2f, 0.5f), max = new(3f, 0f, 4f);

            Vector3 cornersMin = new(float.MaxValue), cornersMax = new(float.MinValue);
            for (int corner = 0; corner < 8; corner++)
            {
                var point = Vector3.Transform(new Vector3((corner & 1) != 0 ? max.X : min.X, (corner & 2) != 0 ? max.Y : min.Y,
                    (corner & 4) != 0 ? max.Z : min.Z), transform);
                cornersMin = Vector3.Min(cornersMin, point);
                cornersMax = Vector3.Max(cornersMax, point);
            }
            var (boxMin, boxMax) = BoxBounds.Transform(min, max, transform);

            AssertNear(cornersMin, boxMin);
            AssertNear(cornersMax, boxMax);
        }
    }
}
