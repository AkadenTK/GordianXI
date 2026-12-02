// tests/Gordian.Engine.Tests/Input/CameraPoseSessionTests.cs
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Engine.Graphics;
using Gordian.Engine.Input;
using Gordian.Engine.Sessions;
using Gordian.Engine.Ui;
using Xunit;

namespace Gordian.Engine.Tests.Input
{
    /// <summary>A character session wires <c>/campose</c> (#766) to its own camera, and a report to its chat log.</summary>
    public sealed class CameraPoseSessionTests
    {
        [Fact]
        public async Task Session_PosesItsOwnCamera_AndPrintsTheReport()
        {
            string name = "CameraPose_" + Guid.NewGuid().ToString("N");
            string path = CameraConfigSessionTests.SettingsPath(name);
            try
            {
                using var session = new CharacterSession(name, 1001, "fixture", new SessionNetworkManager("127.0.0.1", 54230),
                    new InputProfileHub(InputProfile.CreateCompact()));

                var look = await session.ActionService.ExecuteCommandAsync("/campose look 0 0 0 0 0 10", ChatSendKind.Say);
                Assert.True(look.Success);
                Assert.True(session.Locomotion.CameraOverride.IsPosed);

                await session.ActionService.ExecuteCommandAsync("/campose get", ChatSendKind.Say);
                var camera = new ViewportCamera();
                camera.SetPose(session.Locomotion.CameraOverride.Pose!, 16f / 9f);
                session.Locomotion.CameraOverride.Drawn(camera, "posed");

                var lines = new List<ChatLogLine>();
                session.Chat.Log.CopyVisible(0, 20, lines);
                Assert.Contains(lines, line => line.Channel == ChatLogChannel.Notice
                    && line.Text == "Camera pose (posed): look 0.000 0.000 0.000 0.000 0.000 10.000 0.000, fov 60.000");
            }
            finally
            {
                CameraConfigSessionTests.DeleteSettings(path);
            }
        }
    }
}
