// tests/Gordian.Engine.Tests/Capture/CaptureTimelineTests.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Gordian.Core.Network;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Tables;
using Gordian.Core.World;
using Gordian.Engine.Capture;
using Gordian.Engine.Events;
using Gordian.Engine.Input;
using Gordian.Engine.Tests.Resources;
using Gordian.Engine.Ui;
using Gordian.Tests.Shared;
using Xunit;

namespace Gordian.Engine.Tests.Capture
{
    /// <summary>
    /// The capture timeline on a scripted event, frame by frame at 30 fps: the event's begin and clock, its packets, the
    /// effect its 0x2C starts, the gate held by that effect for 2 s, the self-press through the session's input (the
    /// locomotion update reads it as it reads a key the player presses), and the event's end.
    /// </summary>
    public class CaptureTimelineTests
    {
        private const uint Crystal = 0x010E6089;
        private const uint Player = 0x01000001;

        private static byte[] Ref(int index) => new[] { (byte)(0x8000 | index), (byte)((0x8000 | index) >> 8) };

        private static IEnumerable<byte> U32(uint value) => BitConverter.GetBytes(value);

        /// <summary>
        /// Event 155 on the crystal: <c>2C</c> it plays its own <c>bind</c> toward the player, <c>1D</c> shows message 0 (a
        /// prompt), <c>23</c> waits for it, <c>1C</c> waits 10 frames (immediate 1), <c>21</c> ends.
        /// </summary>
        private static byte[] Script()
        {
            var code = new byte[] { 0x2C }.Concat(U32(0x7FFFFFF8)).Concat(U32(0x7FFFFFF0)).Concat(Encoding.ASCII.GetBytes("bind"))
                .Concat(new byte[] { 0x1D }).Concat(Ref(0)).Concat(new byte[] { 0x23, 0x1C }).Concat(Ref(1)).Concat(new byte[] { 0x21 }).ToArray();
            return EventDatBuilder.Build((Crystal, new ushort[] { 155 }, new ushort[] { 0 }, new uint[] { 0, 10 }, code));
        }

        private sealed class Rig
        {
            public required PacketParser Parser;
            public required EventDialogController Events;
            public required PlayerLocomotionController Locomotion;
            public required CaptureTimeline Timeline;
            public required CaptureSettings Settings;
            public readonly List<CaptureRow> Rows = new();

            /// <summary>One presented frame: the update with the press around it, the renderer's advance, then the row.</summary>
            public CaptureRow Frame()
            {
                Timeline.StepFrames = 2;
                Timeline.BeforeTick();
                Locomotion.Update(GameFrameClock.StepTime(2));
                Timeline.AfterTick();
                // The renderer's advance: no models here, so a queued gesture is dropped as a model-less entity's is.
                foreach (var entity in Parser.World.GetAllEntities()) entity.Animation.Advance(2f / 60f, Gordian.Core.Animation.AnimationCategory.Idle, 0, null);
                var row = Timeline.EndFrame(Rows.Count, stamped: Settings.Stamp).Row;
                Rows.Add(row);
                return row;
            }
        }

        private static Rig Start()
        {
            byte[] script = Script();
            var dialog = ZoneDialogTableTests.BuildDialogDat(Encoding.ASCII.GetBytes("Set this as your home point?").Concat(new byte[] { 0x7F, 0x31, 0x00 }).ToArray());
            var parser = new PacketParser(new Gordian.Core.Config.SessionProfile(), (_, _) => System.Threading.Tasks.Task.CompletedTask);
            var events = new EventDialogController(id => id == ZoneEventScript.GetFileId(0) ? script : id == ZoneDialogTable.GetFileId(0) ? dialog : null);
            events.Attach(parser.Progression, parser.ProgressionModule, parser.World, parser.LocalPlayer, new StockUiChat(), new StockUiMenuController(), () => "Akaden");
            parser.LocalPlayer.ServerId = Player;
            parser.World.UpsertEntity(new WorldEntity(Player, 1, EntityType.Player) { Name = "Akaden" });
            parser.World.UpsertEntity(new WorldEntity(Crystal, 0x89, EntityType.Npc) { Name = "Home Point #1" });
            var input = new InputState();
            var profile = KeyboardLayout.Catalog(KeyboardMode.Full); // Confirm on Enter, as the keyboard layouts bind it
            var locomotion = new PlayerLocomotionController(input, profile, parser.World, parser.LocalPlayer) { Events = events };
            var settings = new CaptureSettings();
            var timeline = new CaptureTimeline(events, parser.World, parser.LocalPlayer, input, () => profile, settings);
            return new Rig { Parser = parser, Events = events, Locomotion = locomotion, Timeline = timeline, Settings = settings };
        }

        private static string Json(CaptureRow row)
        {
            var buffer = new System.Buffers.ArrayBufferWriter<byte>();
            using (var json = new Utf8JsonWriter(buffer)) row.WriteJson(json, row.Frame * 33333);
            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        }

        [Fact]
        public void ScriptedEvent_RowsFollowTheEvent_TheGateHoldsForTheEffect_AndThePressAdvancesIt()
        {
            var rig = Start();
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            rig.Timeline.OnPacket(null, new PacketLogEntry { Direction = PacketDirection.Inbound, PacketId = 0x034 });
            rig.Timeline.OnPacket(null, new PacketLogEntry { Direction = PacketDirection.Inbound, PacketId = 0x00D }); // not an event packet

            // Frame 0: tick 0 of the event. The 0x2C's effect starts on the crystal and the prompt opens behind it.
            var first = rig.Frame();
            Assert.Equal(155, first.EventBegin);
            Assert.Equal((155, Crystal, 0L), first.Event);
            Assert.Equal(new[] { new CapturePacket(true, 0x034) }, first.Packets);
            var effect = Assert.Single(first.Starts);
            Assert.Equal((Crystal, "Home Point #1", CaptureItemKind.Effect, "bind"), (effect.Entity, effect.Name, effect.Kind, effect.Routine));
            Assert.Equal("prompt", first.Dialog!.Value.State);
            Assert.Equal(0, first.Dialog.Value.Message);
            Assert.Equal("closed", first.Gate!.Value.State);
            Assert.Equal(new[] { $"effect 0x{Crystal:X8} bind" }, first.Gate.Value.HeldBy);
            Assert.Equal("still", first.Camera);
            Assert.Equal("F000000 E0155 c00000 | bind>Home Point #1", first.Stamp);

            while (rig.Rows.Count < 200 && rig.Rows[^1].EventEnd == null) rig.Frame();

            // The event clock counts the VM's frame delays: 2 a frame.
            for (int f = 0; f < rig.Rows.Count - 1; f++) Assert.Equal(2L * f, rig.Rows[f].Event!.Value.Clock);
            // The effect holds the gate for 2 s (120 ticks: 60 frames), then the hold of 15 frames, then the press.
            int open = rig.Rows.FindIndex(r => r.Gate is { State: "open" });
            Assert.Equal(60, open);
            Assert.StartsWith("F000060 E0155 c00120 | GATE", rig.Rows[open].Stamp);
            int press = rig.Rows.FindIndex(r => r.Press != null);
            Assert.Equal(75, press);
            Assert.Equal(("advance", (int?)null, false), rig.Rows[press].Press);
            Assert.StartsWith("F000075 E0155 c00150 | ADV", rig.Rows[press].Stamp);
            // The press went through the input: the prompt closed on that frame, and the script went on to its end.
            Assert.Equal("none", rig.Rows[press].Dialog!.Value.State);
            Assert.Null(rig.Rows[press].Gate);
            var end = rig.Rows[^1];
            Assert.Equal((155, "finished"), end.EventEnd);
            Assert.Null(end.Event);
            Assert.InRange(end.Frame, press + 5, press + 8); // the 10-frame wait, at 2 a frame
            Assert.False(rig.Locomotion.Camera == null);

            // The JSON row leaves empty fields out.
            string json = Json(rig.Rows[1]);
            Assert.DoesNotContain("\"starts\"", json);
            Assert.DoesNotContain("\"press\"", json);
            Assert.Contains("\"gate\":{\"state\":\"closed\",\"held_by\":[\"effect 0x010E6089 bind\"]}", json);
            Assert.Contains("\"event\":{\"id\":155,\"actor\":\"0x010E6089\",\"clock\":2}", json);
        }

        [Fact]
        public void OutboundPacket_LoggedAgainOrResent_IsListedOnce()
        {
            var rig = Start();
            // 0x05B, 20 bytes: the module logs the payload, each datagram the whole sub-packet with its own sequence.
            byte[] payload = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
            byte[] Whole(ushort sequence) => new byte[] { 0x5B, 0x0A, (byte)sequence, (byte)(sequence >> 8) }.Concat(payload).ToArray();
            rig.Timeline.OnPacket(null, new PacketLogEntry { Direction = PacketDirection.Outbound, PacketId = 0x05B, RawBytes = payload });
            rig.Timeline.OnPacket(null, new PacketLogEntry { Direction = PacketDirection.Outbound, PacketId = 0x05B, RawBytes = Whole(7) });
            rig.Timeline.OnPacket(null, new PacketLogEntry { Direction = PacketDirection.Outbound, PacketId = 0x05B, RawBytes = Whole(8) });
            Assert.Equal(new[] { new CapturePacket(false, 0x05B) }, rig.Frame().Packets);
        }

        [Fact]
        public void ManualMode_NeverPresses()
        {
            var rig = Start();
            rig.Settings.SetMode(CaptureAdvanceMode.Manual);
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            for (int f = 0; f < 120; f++) rig.Frame();
            Assert.DoesNotContain(rig.Rows, r => r.Press != null);
            Assert.Equal("open", rig.Rows[^1].Gate!.Value.State);
            Assert.True(rig.Events.IsWaitingForConfirm);
        }

        [Fact]
        public void StampOff_ChangesNothingElse()
        {
            var on = Start();
            var off = Start();
            off.Settings.Stamp = false;
            on.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            off.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            for (int f = 0; f < 90; f++)
            {
                on.Frame();
                off.Frame();
            }
            for (int f = 0; f < 90; f++)
            {
                Assert.Null(off.Rows[f].Stamp);
                string withStamp = Json(on.Rows[f]);
                string withoutStamp = Json(off.Rows[f]);
                Assert.Equal(withStamp.Substring(0, withStamp.IndexOf(",\"stamp\"", StringComparison.Ordinal)) + "}", withoutStamp);
            }
        }
    }
}
