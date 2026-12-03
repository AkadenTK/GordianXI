// src/Gordian.Engine/Graphics/CameraPose.cs
using System.Numerics;

namespace Gordian.Engine.Graphics
{
    /// <summary>
    /// A camera placed by <c>/campose look</c> (#766): eye and look-at point in server coordinates (the ones <c>!pos</c> and
    /// the packets use: x east, y down, z north), the roll about the line of sight and the vertical field of view, both in
    /// degrees. A class, not a struct, so the command thread can swap it whole while the render thread reads it.
    /// </summary>
    public sealed record CameraPose(Vector3 Eye, Vector3 LookAt, float RollDegrees, float FieldOfViewDegrees);
}
