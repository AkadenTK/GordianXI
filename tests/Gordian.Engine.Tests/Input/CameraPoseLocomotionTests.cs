// tests/Gordian.Engine.Tests/Input/CameraPoseLocomotionTests.cs
using System;
using System.Numerics;
using Gordian.Core.World;
using Gordian.Engine.Graphics;
using Gordian.Engine.Input;
using Xunit;

namespace Gordian.Engine.Tests.Input
{
    /// <summary>
    /// A <c>/campose</c> pose (#766) holds the camera: look, zoom and view changes wait, so <c>off</c> gives back the camera
    /// mode and view the character had, and movement keeps driving the character.
    /// </summary>
    public sealed class CameraPoseLocomotionTests
    {
        private static (PlayerLocomotionController Controller, InputState Input, PlayerEntity Player) CreateHarness()
        {
            var world = new WorldState();
            var player = new LocalPlayerState { ServerId = 0x12345678 };
            var entity = new PlayerEntity(player.ServerId, 1) { Name = "TestPlayer", Position = Vector3.Zero, Direction = 0, IsSpawned = true };
            world.UpsertEntity(entity);
            var input = new InputState();
            return (new PlayerLocomotionController(input, InputProfile.CreateCompact(), world, player), input, entity);
        }

        private static void Tick(PlayerLocomotionController controller) => controller.Update(TimeSpan.FromMilliseconds(16));

        [Theory]
        [InlineData(CameraMode.ThirdPersonOrbital)]
        [InlineData(CameraMode.FirstPerson)]
        [InlineData(CameraMode.FreeCam)]
        public void Off_RestoresTheCameraModeAndView(CameraMode mode)
        {
            var (controller, input, _) = CreateHarness();
            controller.CameraMode = mode;
            controller.CameraPitch = 20f;
            controller.CameraYaw = 135f;
            Tick(controller);
            var before = (controller.CameraMode, controller.CameraPitch, controller.CameraYaw, controller.CameraDistance, controller.Camera.Position);

            controller.CameraOverride.Look(new Vector3(0f, -5f, 0f), new Vector3(0f, -5f, 10f), 0f);
            input.AddMouseDelta(200f, -80f);
            input.AddMouseWheel(3f);
            input.SetKeyDown(GordianKey.V); // Change View
            Tick(controller);
            input.SetKeyUp(GordianKey.V);
            Tick(controller);
            controller.CameraOverride.Clear();
            Tick(controller);

            Assert.Equal(before, (controller.CameraMode, controller.CameraPitch, controller.CameraYaw, controller.CameraDistance, controller.Camera.Position));
        }

        [Fact]
        public void MouseLook_StillTurnsTheCamera_WithoutAPose()
        {
            var (controller, input, _) = CreateHarness();
            controller.CameraYaw = 0f;
            controller.CameraOverride.Look(Vector3.Zero, Vector3.UnitZ, 0f);
            input.AddMouseDelta(100f, 0f);
            Tick(controller);
            controller.CameraOverride.Clear();
            Tick(controller);
            Assert.Equal(0f, controller.CameraYaw); // the movement made while posed was dropped
            input.AddMouseDelta(100f, 0f);
            Tick(controller);
            Assert.NotEqual(0f, controller.CameraYaw);
        }

        /// <summary>Running with the camera off the heading swings the third-person camera in behind it...</summary>
        [Fact]
        public void RunningCharacter_IsFollowedByTheCamera()
        {
            var (controller, input, _) = CreateHarness();
            controller.CameraYaw = 90f; // the character faces east (0)
            input.AutorunActive = true;
            controller.Update(TimeSpan.FromSeconds(0.5));
            Assert.True(controller.CameraYaw < 89f);
        }

        /// <summary>... but not while posed.</summary>
        [Fact]
        public void RunningCharacter_IsNotFollowed_WhilePosed()
        {
            var (controller, input, _) = CreateHarness();
            controller.CameraYaw = 90f;
            controller.CameraOverride.Look(Vector3.Zero, Vector3.UnitZ, 0f);
            input.AutorunActive = true;
            controller.Update(TimeSpan.FromSeconds(0.5));
            Assert.Equal(90f, controller.CameraYaw);
        }

        [Theory]
        [InlineData(CameraMode.ThirdPersonOrbital)]
        [InlineData(CameraMode.FreeCam)]
        public void Movement_DrivesTheCharacter_WhilePosed(CameraMode mode)
        {
            var (controller, input, player) = CreateHarness();
            controller.CameraMode = mode;
            Tick(controller);
            var cameraBefore = controller.Camera.Position;
            controller.CameraOverride.Look(new Vector3(0f, -5f, 0f), new Vector3(0f, -5f, 10f), 0f);
            input.SetKeyDown(GordianKey.W);
            controller.Update(TimeSpan.FromSeconds(0.5));
            input.SetKeyUp(GordianKey.W);
            Assert.True(player.Position.Length() > 1f);
            Assert.Equal(cameraBefore, controller.Camera.Position);
            Assert.Equal(mode, controller.CameraMode);
        }
    }
}
