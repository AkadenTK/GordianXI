// tests/Gordian.Engine.Tests/Graphics/ViewportCameraTests.cs
using System;
using System.Numerics;
using Gordian.Engine.Graphics;
using Xunit;

namespace Gordian.Engine.Tests.Graphics
{
    public class ViewportCameraTests
    {
        /// <summary>A level camera (display space) at the origin looking along +Z, 16:9.</summary>
        private static ViewportCamera LevelCamera()
        {
            var camera = new ViewportCamera { AspectRatio = 16f / 9f };
            camera.SetLookAt(Vector3.Zero, new Vector3(0f, 0f, 10f));
            return camera;
        }

        /// <summary>
        /// The server position <paramref name="along"/> yalms out along the view's right edge on the ground plane, then
        /// <paramref name="past"/> yalms square to that edge, outwards.
        /// </summary>
        private static Vector3 PastRightEdge(ViewportCamera camera, float along, float past, float height = 0f)
        {
            float halfWidth = 1f / camera.ProjectionMatrix.M11;
            // Display space: forward +Z; the edge and its outward normal in the (lateral X, depth Z) plane.
            var edge = Vector2.Normalize(new Vector2(halfWidth, 1f));
            var outward = new Vector2(edge.Y, -edge.X);
            var point = (edge * along) + (outward * past);
            return ViewportCamera.ServerToDisplay(new Vector3(point.X, height, point.Y));
        }

        /// <summary>
        /// #955: retail talks to an NPC up to 1 yalm past the view's left or right edge (0.94 talked, 1.09 refused at 5.8
        /// yalms), whatever the camera's pitch.
        /// </summary>
        [Fact]
        public void Shows_TakesTheHorizontalFieldAndAYalmPastItsEdges()
        {
            var camera = LevelCamera();
            Assert.True(camera.Shows(ViewportCamera.ServerToDisplay(new Vector3(0f, 0f, 4f))));
            Assert.True(camera.Shows(PastRightEdge(camera, 5f, 0.9f)));
            Assert.False(camera.Shows(PastRightEdge(camera, 5f, 1.1f)));
            // Far above or below the picture: the pitch plays no part.
            Assert.True(camera.Shows(PastRightEdge(camera, 5f, 0.9f, height: 40f)));
            Assert.True(camera.Shows(ViewportCamera.ServerToDisplay(new Vector3(0f, -30f, 3f))));
            // Behind the eye.
            Assert.False(camera.Shows(ViewportCamera.ServerToDisplay(new Vector3(0f, 0f, -3f))));
        }

        /// <summary>The check takes server coordinates: the renderer's display space mirrors x (#766).</summary>
        [Fact]
        public void Shows_TakesServerCoordinates()
        {
            var camera = new ViewportCamera { AspectRatio = 16f / 9f };
            // Display space looking along -X: server +X is in front.
            camera.SetLookAt(Vector3.Zero, new Vector3(-10f, 0f, 0f));
            Assert.True(camera.Shows(new Vector3(5f, 0f, 0f)));
            Assert.False(camera.Shows(new Vector3(-5f, 0f, 0f)));
        }

        [Fact]
        public void ViewportCamera_AimPoint_TurnsTheViewTowardItWithoutMovingTheCamera()
        {
            var camera = new ViewportCamera { Mode = CameraMode.ThirdPersonOrbital, EyeOffset = Vector3.Zero };
            camera.Update(Vector3.Zero, 0f, 0f, 10f, 16f / 9f);
            var unaimed = camera.Position;
            var plain = Vector3.Normalize(camera.Target - camera.Position);

            camera.AimPoint = new Vector3(0f, 0f, 30f);
            camera.AimBlend = 1f;
            camera.Update(Vector3.Zero, 0f, 0f, 10f, 16f / 9f);

            Assert.Equal(unaimed, camera.Position);
            var aimed = Vector3.Normalize(camera.Target - camera.Position);
            var toAim = Vector3.Normalize(new Vector3(0f, 0f, 30f) - camera.Position);
            Assert.True(Vector3.Dot(aimed, toAim) > 0.999f);
            Assert.True(Vector3.Dot(aimed, plain) < 0.9f);

            camera.AimBlend = 0f;
            camera.Update(Vector3.Zero, 0f, 0f, 10f, 16f / 9f);
            Assert.True(Vector3.Dot(Vector3.Normalize(camera.Target - camera.Position), plain) > 0.999f);
        }

        [Fact]
        public void ViewportCamera_ThirdPersonOrbital_PositionsEyeBehindTarget()
        {
            var camera = new ViewportCamera
            {
                Mode = CameraMode.ThirdPersonOrbital,
                EyeOffset = Vector3.Zero
            };

            // Target at (0, 0, 0), looking forward (Pitch = 0, Yaw = 0) at distance 10
            camera.Update(Vector3.Zero, pitch: 0.0f, yaw: 0.0f, distance: 10.0f, aspectRatio: 16.0f / 9.0f);

            Assert.Equal(Vector3.Zero, camera.Target);
            // Forward is (-cosY * cosP, sinP, -sinY * cosP): Yaw follows the FFXI wire heading
            // convention (0=East/+X, 90=South/-Z), negated on X because the renderer displays
            // entities at a mirrored X coordinate (see EntityRenderer: pos = (-x, -y, z)).
            // yaw = 0 => forward = (-1, 0, 0), eye = target - forward * dist = (10, 0, 0)
            Assert.InRange(camera.Position.X, 9.99f, 10.01f);
            Assert.InRange(camera.Position.Y, -0.01f, 0.01f);
            Assert.InRange(camera.Position.Z, -0.01f, 0.01f);
        }

        [Fact]
        public void ViewportCamera_ThirdPersonOrbital_PositivePitchElevatesEyeAboveTarget()
        {
            var camera = new ViewportCamera
            {
                Mode = CameraMode.ThirdPersonOrbital,
                EyeOffset = Vector3.Zero
            };

            // Target at (0, 0, 0), looking down at target with positive elevation (Pitch = +30 degrees, Yaw = 0) at distance 10
            camera.Update(Vector3.Zero, pitch: 30.0f, yaw: 0.0f, distance: 10.0f, aspectRatio: 16.0f / 9.0f);

            Assert.Equal(Vector3.Zero, camera.Target);
            // sin(30 deg) = 0.5 => eye.Y = 10 * 0.5 = 5.0f
            // cos(30 deg) = 0.866 => eye.X = 10 * 0.866 = 8.66f (yaw = 0 => mirrored -X forward)
            Assert.InRange(camera.Position.X, 8.60f, 8.70f);
            Assert.InRange(camera.Position.Y, 4.99f, 5.01f);
            Assert.InRange(camera.Position.Z, -0.01f, 0.01f);
        }

        [Fact]
        public void ViewportCamera_FirstPerson_PositionsEyeAtTargetEyeLevel()
        {
            var camera = new ViewportCamera
            {
                Mode = CameraMode.FirstPerson,
                EyeOffset = new Vector3(0, 1.5f, 0)
            };

            var playerPos = new Vector3(10, 0, 20);
            camera.Update(playerPos, pitch: 10.0f, yaw: 270.0f, distance: 6.0f, aspectRatio: 16.0f / 9.0f);

            // Eye position should equal playerPos + eyeOffset exactly
            Assert.Equal(new Vector3(10, 1.5f, 20), camera.Position);
            // Target should be in front of the eye
            Assert.True(camera.Target.Z > camera.Position.Z); // Yaw 270 degrees points along +Z (North)
        }

        [Fact]
        public void ViewportCamera_FirstPerson_UsesTheCharactersEyeHeight()
        {
            // #305: the drawn character's eye level (an Elvaan male's 1.94 yalms) wins over the fixed eye offset; the
            // orbit camera keeps the offset.
            var camera = new ViewportCamera
            {
                Mode = CameraMode.FirstPerson,
                EyeOffset = new Vector3(0, 1.3f, 0),
                FirstPersonEyeHeight = 1.94f,
            };
            camera.Update(new Vector3(10, 0, 20), pitch: 0.0f, yaw: 270.0f, distance: 6.0f, aspectRatio: 16.0f / 9.0f);
            Assert.Equal(new Vector3(10, 1.94f, 20), camera.Position);

            camera.FirstPersonEyeHeight = null;
            camera.Update(new Vector3(10, 0, 20), pitch: 0.0f, yaw: 270.0f, distance: 6.0f, aspectRatio: 16.0f / 9.0f);
            Assert.Equal(new Vector3(10, 1.3f, 20), camera.Position);
        }

        [Fact]
        public void ViewportCamera_FreeCam_MovesIndependentOfPlayer()
        {
            var camera = new ViewportCamera
            {
                Mode = CameraMode.FreeCam
            };

            camera.SetLookAt(new Vector3(0, 10, 0), new Vector3(0, 10, 10));

            // Move forward; at Yaw = 0 (default), forward is mirrored East, i.e. -X
            camera.MoveFreeCam(new Vector3(0, 0, 5.0f), pitchDelta: 0.0f, yawDelta: 0.0f);

            // Eye position should have translated forward
            Assert.True(camera.Position.X < 0.0f);
        }

        [Fact]
        public void ViewportCamera_FreeCam_KeepsTheOrbitViewWhenEntered()
        {
            // Orbiting at pitch 20 the camera sits above the player looking down; the free camera taking over at the same
            // eye, pitch and yaw must look the same way (it used to look up, the mirror image).
            var camera = new ViewportCamera();
            camera.Update(Vector3.Zero, pitch: 20.0f, yaw: 30.0f, distance: 6.0f, aspectRatio: 1.5f);
            var orbitForward = Vector3.Normalize(camera.Target - camera.Position);
            var eye = camera.Position;

            camera.Mode = CameraMode.FreeCam;
            camera.SetFreeCamPose(eye, 20.0f, 30.0f, 1.5f);
            var freeForward = Vector3.Normalize(camera.Target - camera.Position);

            Assert.Equal(eye, camera.Position);
            Assert.True(Vector3.Dot(orbitForward, freeForward) > 0.999f, $"orbit {orbitForward} vs free {freeForward}");
            Assert.True(freeForward.Y < 0.0f); // looking down
        }

        /// <summary>
        /// Entering the free camera from third person opens on the exact view the player had, lock-on aim included: same
        /// eye, same look direction (#551).
        /// </summary>
        [Theory]
        [InlineData(15f, 0f, 0f)]
        [InlineData(40f, 200f, 0f)]
        [InlineData(-10f, 300f, 1f)] // locked on: the view looks off the orbit yaw
        public void ViewportCamera_FreeCamEntry_FromThirdPersonKeepsTheView(float pitch, float yaw, float aimBlend)
        {
            var player = new Vector3(5f, -2f, 7f);
            var camera = new ViewportCamera { Mode = CameraMode.ThirdPersonOrbital, AimPoint = new Vector3(-20f, -2f, 30f), AimBlend = aimBlend };
            camera.Update(player, pitch, yaw, 8f, 1.5f);
            var eye = camera.Position;
            var forward = camera.Forward;

            var entry = ViewportCamera.FreeCamEntryPose(camera, CameraMode.ThirdPersonOrbital, player, 8f);
            var free = new ViewportCamera { Mode = CameraMode.FreeCam };
            free.SetFreeCamPose(entry.Position, entry.Pitch, entry.Yaw, 1.5f);

            Assert.Equal(eye, free.Position);
            Assert.True(Vector3.Dot(forward, free.Forward) > 0.9999f, $"third person {forward} vs free {free.Forward}");
        }

        /// <summary>
        /// Entering the free camera from first person (Change View cycles third, first, free) opened inside the head (#551):
        /// it now opens on the third-person view of the same look, outside the character and looking at it.
        /// </summary>
        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(-30f, 120f)] // first person looking down (first person's pitch tilts the other way)
        [InlineData(30f, 250f)]  // looking up: the free camera is held to the orbit's pitch range
        public void ViewportCamera_FreeCamEntry_FromFirstPersonStartsOutsideTheCharacter(float pitch, float yaw)
        {
            var player = new Vector3(5f, -2f, 7f);
            var camera = new ViewportCamera { Mode = CameraMode.FirstPerson, FirstPersonEyeHeight = 1.66f };
            camera.Update(player, pitch, yaw, 0.5f, 1.5f);
            var head = camera.Position;
            var firstPersonLook = camera.Forward;

            var entry = ViewportCamera.FreeCamEntryPose(camera, CameraMode.FirstPerson, player, 8f);
            var free = new ViewportCamera { Mode = CameraMode.FreeCam };
            free.SetFreeCamPose(entry.Position, entry.Pitch, entry.Yaw, 1.5f);

            Assert.True(Vector3.Distance(free.Position, head) > 6f, $"free camera at {free.Position}, head at {head}");
            // It looks at the character (the orbit look-at point above its feet) ...
            var toCharacter = Vector3.Normalize(player + camera.EyeOffset - free.Position);
            Assert.True(Vector3.Dot(toCharacter, free.Forward) > 0.999f, $"looks {free.Forward}, character at {toCharacter}");
            // ... facing the way first person did (the same heading; the same tilt unless it was held to the orbit range).
            var flatFirst = Vector3.Normalize(firstPersonLook with { Y = 0f });
            var flatFree = Vector3.Normalize(free.Forward with { Y = 0f });
            Assert.True(Vector3.Dot(flatFirst, flatFree) > 0.9999f);
            if (pitch <= 15f) Assert.True(Vector3.Dot(firstPersonLook, free.Forward) > 0.9999f);
            Assert.True(free.Position.Y >= player.Y + 0.25f - 1e-4f); // not under the floor
        }

        [Fact]
        public void ViewportCamera_FreeCamAngles_InvertFreeCamForward()
        {
            foreach (var (pitch, yaw) in new[] { (0f, 0f), (20f, 30f), (-45f, 200f), (79f, 359f) })
            {
                var (p, y) = ViewportCamera.FreeCamAngles(ViewportCamera.FreeCamForward(pitch, yaw));
                Assert.Equal(pitch, p, 3);
                Assert.Equal(yaw, y, 3);
            }
        }

        [Fact]
        public void ViewportCamera_FreeCam_FliesWhereItLooks()
        {
            var camera = new ViewportCamera { Mode = CameraMode.FreeCam };
            camera.SetFreeCamPose(new Vector3(0, 10, 0), pitch: 30.0f, yaw: 0.0f, aspectRatio: 1.5f);
            var before = camera.Position;

            camera.MoveFreeCam(new Vector3(0, 0, 1.0f), pitchDelta: 0.0f, yawDelta: 0.0f);

            var moved = Vector3.Normalize(camera.Position - before);
            Assert.True(Vector3.Dot(moved, ViewportCamera.FreeCamForward(30.0f, 0.0f)) > 0.999f);
            Assert.True(camera.Position.Y < before.Y); // forward while looking down descends
        }

        [Fact]
        public void BoundingFrustum_IntersectsBox_CorrectlyIdentifiesVisibility()
        {
            var camera = new ViewportCamera();
            // Position camera at (0, 0, -10) looking toward origin (0, 0, 0)
            camera.SetLookAt(new Vector3(0, 0, -10), Vector3.Zero);

            var frustum = camera.Frustum;

            // Box directly at origin (inside view)
            var boxInsideMin = new Vector3(-1, -1, -1);
            var boxInsideMax = new Vector3(1, 1, 1);
            Assert.True(frustum.IntersectsBox(boxInsideMin, boxInsideMax));

            // Box far behind camera at (0, 0, -50)
            var boxBehindMin = new Vector3(-2, -2, -60);
            var boxBehindMax = new Vector3(2, 2, -50);
            Assert.False(frustum.IntersectsBox(boxBehindMin, boxBehindMax));

            // Box far to the right beyond horizontal field of view
            var boxFarRightMin = new Vector3(500, -2, 0);
            var boxFarRightMax = new Vector3(510, 2, 5);
            Assert.False(frustum.IntersectsBox(boxFarRightMin, boxFarRightMax));
        }

        [Fact]
        public void ZoneEnvironmentSettings_Presets_HaveValidRanges()
        {
            var day = ZoneEnvironmentSettings.CreateDay();
            var night = ZoneEnvironmentSettings.CreateNight();
            var dusk = ZoneEnvironmentSettings.CreateDusk();

            Assert.True(day.FogEnd > day.FogStart);
            Assert.True(night.FogEnd > night.FogStart);
            Assert.True(dusk.FogEnd > dusk.FogStart);

            Assert.InRange(day.SunDirection.Length(), 0.99f, 1.01f);
            Assert.InRange(night.SunDirection.Length(), 0.99f, 1.01f);
        }

        [Fact]
        public void ViewportCamera_ThirdPersonOrbital_ClampsPitchFloorToNegative15Degrees()
        {
            var camera = new ViewportCamera
            {
                Mode = CameraMode.ThirdPersonOrbital
            };

            camera.Pitch = -60.0f;
            Assert.Equal(-15.0f, camera.Pitch);

            camera.Update(new Vector3(0, 10, 0), pitch: -45.0f, yaw: 0.0f, distance: 10.0f, aspectRatio: 16f / 9f);
            Assert.Equal(-15.0f, camera.Pitch);
        }

        [Fact]
        public void ViewportCamera_ThirdPersonOrbital_EnforcesGroundFloorSafeguard()
        {
            var camera = new ViewportCamera
            {
                Mode = CameraMode.ThirdPersonOrbital,
                EyeOffset = new Vector3(0, 1.3f, 0)
            };

            // Player standing at Y = 5.0f. Ground is at Y = 5.0f.
            // With negative pitch (-15 deg) and maximum distance (30 yalms),
            // camera Y would naturally sink into the ground without safeguard.
            camera.Update(new Vector3(0, 5.0f, 0), pitch: -15.0f, yaw: 0.0f, distance: 30.0f, aspectRatio: 16f / 9f);

            // Position.Y must never drop below targetPosition.Y + 0.25f (5.25f)
            Assert.True(camera.Position.Y >= 5.25f, $"Camera Position.Y {camera.Position.Y} was below ground floor 5.25f");
        }
    }
}
