// tests/Gordian.Engine.Tests/Capture/CaptureTimelineTests.cs
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Gordian.Core.Animation;
using Gordian.Core.Config;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Tables;
using Gordian.Core.Resources.Ui;
using Gordian.Core.World;
using Gordian.Engine.Actions;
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
                foreach (var entity in Parser.World.GetAllEntities()) entity.Animation.Advance(2f / 60f, AnimationCategory.Idle, 0, null);
                var row = Timeline.EndFrame(Rows.Count, stamped: Settings.Stamp).Row;
                Rows.Add(row);
                return row;
            }
        }

        /// <summary>
        /// Event 155 on the crystal asking a query: <c>24</c> message 0 (default row 0, none hidden), <c>25</c> waits for the
        /// answer, <c>21</c> ends.
        /// </summary>
        private static byte[] QueryScript() =>
            EventDatBuilder.Build((Crystal, new ushort[] { 155 }, new ushort[] { 0 }, new uint[] { 0, 0, 0 },
                new byte[] { 0x24 }.Concat(Ref(0)).Concat(Ref(1)).Concat(Ref(2)).Concat(new byte[] { 0x25, 0x21 }).ToArray()));

        /// <summary>A query message: a comment line, then (0x0B) its rows, one per line (0x07).</summary>
        private static byte[] QueryMessage() =>
            Encoding.ASCII.GetBytes("Participate in the experiment?").Concat(new byte[] { 0x0B })
                .Concat(Encoding.ASCII.GetBytes("I'd love to.")).Concat(new byte[] { 0x07 })
                .Concat(Encoding.ASCII.GetBytes("I'm not sure it's for me.")).ToArray();

        /// <summary>The retail "query" window's frame and rows, so the menus can open the query (StockUiQueryMenuTests).</summary>
        private static UiResourceLibrary QueryLibrary() =>
            UiResourceLibrary.FromDefinitions(new[]
            {
                new UiMenuDefinition
                {
                    Name = StockUiMenuController.QueryMenu,
                    Frame = new UiMenuFrame { X = 16, Y = 208, Width = 366, Height = 88 },
                    Buttons = new List<UiMenuButton>
                    {
                        new() { ButtonId = 1, X = 28, Y = 28, Width = 132, Height = 16, NavUp = 1, NavDown = 2, NavLeft = 1, NavRight = 1 },
                        new() { ButtonId = 2, X = 28, Y = 48, Width = 132, Height = 16, NavUp = 1, NavDown = 3, NavLeft = 2, NavRight = 2 },
                        new() { ButtonId = 3, X = 28, Y = 68, Width = 132, Height = 16, NavUp = 2, NavDown = 3, NavLeft = 3, NavRight = 3 },
                    },
                },
            });

        /// <summary>
        /// The rig: the event controller on a packet parser, the player and the crystal, and the locomotion update reading
        /// the input. With <paramref name="query"/>, the query event and an action service whose menus take the menu keys.
        /// <paramref name="message"/> replaces the scripted event's message 0 (a prompt by default).
        /// </summary>
        private static Rig Start(bool query = false, byte[]? message = null)
        {
            byte[] script = query ? QueryScript() : Script();
            var dialog = ZoneDialogTableTests.BuildDialogDat(query ? QueryMessage()
                : message ?? Encoding.ASCII.GetBytes("Set this as your home point?").Concat(new byte[] { 0x7F, 0x31, 0x00 }).ToArray());
            var parser = new PacketParser(new SessionProfile(), (_, _) => Task.CompletedTask);
            var events = new EventDialogController(id => id == ZoneEventScript.GetFileId(0) ? script : id == ZoneDialogTable.GetFileId(0) ? dialog : null);
            PlayerActionService? service = null;
            if (query)
            {
                var profileState = new SessionProfile();
                Task Send(ReadOnlyMemory<byte> chunk, bool urgent) => Task.CompletedTask;
                service = new PlayerActionService(profileState, parser.World, parser.LocalPlayer,
                    new CombatPacketModule(new CombatState(), parser.LocalPlayer, Send), new ChatPacketModule(Send),
                    new PartyPacketModule(new PartyState(), Send), new EntityPacketModule(parser.World, parser.LocalPlayer, Send),
                    new LifecyclePacketModule(profileState, Send), Send);
                service.Menus.Library = QueryLibrary();
            }
            events.Attach(parser.Progression, parser.ProgressionModule, parser.World, parser.LocalPlayer, new StockUiChat(),
                service?.Menus ?? new StockUiMenuController(), () => "Akaden");
            parser.LocalPlayer.ServerId = Player;
            parser.World.UpsertEntity(new WorldEntity(Player, 1, EntityType.Player) { Name = "Akaden" });
            parser.World.UpsertEntity(new WorldEntity(Crystal, 0x89, EntityType.Npc) { Name = "Home Point #1" });
            var input = new InputState();
            var profile = KeyboardLayout.Catalog(KeyboardMode.Full); // Confirm on Enter, as the keyboard layouts bind it
            var locomotion = new PlayerLocomotionController(input, profile, parser.World, parser.LocalPlayer, service) { Events = events };
            var settings = new CaptureSettings();
            var timeline = new CaptureTimeline(events, parser.World, parser.LocalPlayer, input, () => profile, settings);
            return new Rig { Parser = parser, Events = events, Locomotion = locomotion, Timeline = timeline, Settings = settings };
        }

        private static string Json(CaptureRow row)
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var json = new Utf8JsonWriter(buffer)) row.WriteJson(json, row.Frame * 33333);
            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        }

        /// <summary>Starts event 155 and runs frames until it ends (at most 200).</summary>
        private static Rig RunScriptedEvent()
        {
            var rig = Start();
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            do rig.Frame(); while (rig.Rows.Count < 200 && rig.Rows[^1].EventEnd == null);
            return rig;
        }

        [Fact]
        public void ScriptedEvent_FirstFrame_IsTickZero_WithTheEffectAndThePromptBehindIt()
        {
            var first = RunScriptedEvent().Rows[0];
            Assert.Equal(155, first.EventBegin);
            Assert.Equal((155, Crystal, 0L), first.Event);
            var effect = Assert.Single(first.Starts);
            Assert.Equal((Crystal, "Home Point #1", CaptureItemKind.Effect, "bind"), (effect.Entity, effect.EntityName, effect.Kind, effect.Name));
            Assert.Equal(CaptureDialogState.Prompt, first.Dialog!.Value.State);
            Assert.Equal(0, first.Dialog.Value.Message);
            Assert.Equal(CaptureGateState.Closed, first.Gate!.Value.State);
            Assert.Equal(new[] { $"effect 0x{Crystal:X8} bind" }, first.Gate.Value.HeldBy);
            Assert.Equal("still", first.Camera);
            Assert.Equal("F000000 E0155 c00000 | +1", first.Stamp); // the stamp names routines and lone clips, and counts effects
        }

        [Fact]
        public void EventPackets_AreListed_OthersAreNot()
        {
            var rig = Start();
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            rig.Timeline.OnPacket(null, new PacketLogEntry { Direction = PacketDirection.Inbound, PacketId = 0x034 });
            rig.Timeline.OnPacket(null, new PacketLogEntry { Direction = PacketDirection.Inbound, PacketId = 0x00D }); // not an event packet
            Assert.Equal(new[] { new CapturePacket(true, 0x034) }, rig.Frame().Packets);
        }

        [Fact]
        public void EventClock_CountsTheVmsFrameDelays_TwoAFrame()
        {
            var rows = RunScriptedEvent().Rows;
            for (int f = 0; f < rows.Count - 1; f++) Assert.Equal(2L * f, rows[f].Event!.Value.Clock);
        }

        [Fact]
        public void ScriptedEvent_TheGateHoldsForTheEffect_AndThePressAdvancesIt()
        {
            var rows = RunScriptedEvent().Rows;
            // The effect holds the gate for 2 s (120 ticks: 60 frames), then the hold of 15 frames, then the press.
            int open = rows.FindIndex(r => r.Gate is { State: CaptureGateState.Open });
            Assert.Equal(60, open);
            Assert.StartsWith("F000060 E0155 c00120 | GATE", rows[open].Stamp);
            int press = rows.FindIndex(r => r.Press != null);
            Assert.Equal(75, press);
            Assert.Equal(new CapturePress(CapturePressKind.Advance, null, false), rows[press].Press);
            Assert.StartsWith("F000075 E0155 c00150 | GATE ADV", rows[press].Stamp);
            // The press went through the input: the prompt closed on that frame, and the script went on to its end. The press
            // row keeps the gate it was pressed under.
            Assert.Equal(CaptureDialogState.None, rows[press].Dialog!.Value.State);
            Assert.Equal(CaptureGateState.Open, rows[press].Gate!.Value.State);
            var end = rows[^1];
            Assert.Equal((155, "finished"), end.EventEnd);
            Assert.Null(end.Event);
            Assert.InRange(end.Frame, press + 5, press + 8); // the 10-frame wait, at 2 a frame
        }

        [Fact]
        public void JsonRow_LeavesEmptyFieldsOut()
        {
            string json = Json(RunScriptedEvent().Rows[1]);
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
        public void QueryAnswer_PressFrameAndTheFramesUntilTheMenuCloses_NeitherWaitNorPause()
        {
            var rig = Start(query: true);
            rig.Settings.SetChoices(new[] { 2 });
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            do rig.Frame(); while (rig.Rows.Count < 200 && rig.Rows[^1].EventEnd == null);

            var first = rig.Rows[0];
            Assert.Equal((CaptureDialogState.Choice, (int?)0), (first.Dialog!.Value.State, first.Dialog.Value.Message));
            Assert.Equal(new[] { "I'd love to.", "I'm not sure it's for me." }, first.Dialog.Value.Options);
            // Nothing holds the gate: open on frame 0, where the answer is taken; the cursor moves down a row on frame 1, during
            // the hold, and the confirm comes on frame 15, the hold's end.
            Assert.Equal(CaptureGateState.Open, first.Gate!.Value.State);
            int press = rig.Rows.FindIndex(r => r.Press != null);
            Assert.Equal(15, press);
            var pressed = rig.Rows[press];
            Assert.Equal(new CapturePress(CapturePressKind.Choice, 2, false), pressed.Press);
            Assert.Equal("F000015 E0155 c00030 | GATE ADV", pressed.Stamp);
            // The press frame and the frames until the menu closes: the gate is open (and stamped), nothing waits or pauses.
            for (int f = press; f < rig.Rows.Count && rig.Rows[f].Dialog is { State: CaptureDialogState.Choice }; f++)
            {
                Assert.Equal(CaptureGateState.Open, rig.Rows[f].Gate!.Value.State);
                Assert.Null(rig.Rows[f].Pause);
                Assert.DoesNotContain("CHOICE", rig.Rows[f].Stamp);
                Assert.Contains("GATE", rig.Rows[f].Stamp);
            }
            Assert.DoesNotContain(rig.Rows, r => r.Pause != null || r.Gate is { State: CaptureGateState.Waiting });
            Assert.Equal((155, "finished"), rig.Rows[^1].EventEnd);
            Assert.Equal(1, rig.Events.WorkZone.Selection); // the second row, 0-based
        }

        [Fact]
        public void QueryConfirm_WaitsUntilTheCursorIsOnTheRow()
        {
            // A one-frame hold: the gate asks for the press on frame 1, but the cursor reaches row 2 only on frame 1, so the
            // confirm waits a frame for it.
            var rig = Start(query: true);
            rig.Settings.SetChoices(new[] { 2 });
            rig.Settings.HoldFrames = 1;
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            do rig.Frame(); while (rig.Rows.Count < 60 && rig.Rows[^1].EventEnd == null);
            int press = rig.Rows.FindIndex(r => r.Press != null);
            Assert.Equal(2, press);
            Assert.Equal(new CapturePress(CapturePressKind.Choice, 2, false), rig.Rows[press].Press);
            Assert.Equal(1, rig.Events.WorkZone.Selection);
        }

        [Fact]
        public void QueryWithNoAnswer_WaitsAndPauses_UntilChooseAddsOne()
        {
            var rig = Start(query: true);
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            for (int f = 0; f < 30; f++) rig.Frame();
            Assert.All(rig.Rows, r => Assert.Equal((CaptureGateState.Waiting, "choice"), (r.Gate!.Value.State, r.Pause)));
            Assert.EndsWith("| CHOICE", rig.Rows[^1].Stamp);

            rig.Settings.AddChoice(1);
            while (rig.Rows.Count < 200 && rig.Rows[^1].EventEnd == null) rig.Frame();
            int press = rig.Rows.FindIndex(r => r.Press != null);
            // The hold passed long ago: frame 30 sees the answer, frame 31 confirms it (row 1 is already under the cursor).
            Assert.Equal(31, press);
            Assert.Equal(new CapturePress(CapturePressKind.Choice, 1, false), rig.Rows[press].Press);
            Assert.Null(rig.Rows[press].Pause);
            Assert.Equal(0, rig.Events.WorkZone.Selection);
        }

        [Fact]
        public void ClipStart_WritesItsRoutineLoopsAndBlendIn_ARoutineStartNoneOfThem()
        {
            var row = new CaptureRow
            {
                Frame = 7,
                Starts = new[]
                {
                    new CaptureStart(0x010E62B1, "Gondebaud", CaptureItemKind.Routine, "tlk0", Length: 239),
                    new CaptureStart(0x010E62B1, "Gondebaud", CaptureItemKind.Clip, "ta00", "tlk0", false, 53, BlendIn: 4),
                    new CaptureStart(0x010E62B1, "Gondebaud", CaptureItemKind.Clip, "idl0", null, true, 128),
                },
            };
            string json = Json(row);
            Assert.Contains("{\"entity\":\"0x010E62B1\",\"entity_name\":\"Gondebaud\",\"kind\":\"routine\",\"name\":\"tlk0\",\"length\":239}", json);
            Assert.Contains("{\"entity\":\"0x010E62B1\",\"entity_name\":\"Gondebaud\",\"kind\":\"clip\",\"name\":\"ta00\",\"routine\":\"tlk0\",\"loops\":false,\"blend_in\":4,\"length\":53}", json);
            Assert.Contains("{\"entity\":\"0x010E62B1\",\"entity_name\":\"Gondebaud\",\"kind\":\"clip\",\"name\":\"idl0\",\"loops\":true,\"length\":128}", json);
        }

        [Fact]
        public void ManualMode_NeverPresses()
        {
            var rig = Start();
            rig.Settings.SetMode(CaptureAdvanceMode.Manual);
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            for (int f = 0; f < 120; f++) rig.Frame();
            Assert.DoesNotContain(rig.Rows, r => r.Press != null);
            Assert.Equal(CaptureGateState.Open, rig.Rows[^1].Gate!.Value.State);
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

        /// <summary>
        /// The frame's steps without the renderer's pass, as for an actor the renderer does not draw: a gesture the script
        /// queued on it is not taken in.
        /// </summary>
        [Fact]
        public void GestureQueuedOnAnActorNotDrawn_HoldsTheGateAsPending()
        {
            var rig = Start();
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            rig.Timeline.StepFrames = 2;
            rig.Timeline.BeforeTick();
            rig.Locomotion.Update(GameFrameClock.StepTime(2));
            rig.Timeline.AfterTick();
            var row = rig.Timeline.EndFrame(0, stamped: false).Row;
            // The script's 0x2C bind is both a gesture on the crystal's body and an effect; the routine comes first.
            Assert.Equal(new[] { $"routine pending 0x{Crystal:X8} bind", $"effect 0x{Crystal:X8} bind" }, row.Gate!.Value.HeldBy);
            Assert.Equal(CaptureGateState.Closed, row.Gate.Value.State);
        }

        [Fact]
        public void GestureDroppedByTheRenderersPass_NoLongerHoldsTheGate()
        {
            // The rig's renderer pass advances the crystal with no model, which drops the queued gesture.
            var first = RunScriptedEvent().Rows[0];
            Assert.DoesNotContain(first.Gate!.Value.HeldBy, h => h.StartsWith("routine pending", StringComparison.Ordinal));
        }

        /// <summary>
        /// A task of the main scheduler on the crystal holds the gate as a routine from the frame it starts until its length
        /// runs out: 10 frames, at 2 a frame, end on the fifth update after it starts.
        /// </summary>
        [Fact]
        public void SchedulerTask_HoldsTheGateAsARoutine_UntilItRunsOut()
        {
            var rig = Start();
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            rig.Frame();
            var scene = rig.Events.RunningScene!;
            scene.AddTask(scene.NewTaskId(), 30840, BitConverter.ToUInt32(Encoding.ASCII.GetBytes("s001")), Crystal, Crystal, 10);
            for (int f = 0; f < 6; f++) rig.Frame();

            string hold = $"routine 0x{Crystal:X8} s001";
            var started = rig.Rows[1];
            Assert.Equal(new[] { hold, $"effect 0x{Crystal:X8} bind" }, started.Gate!.Value.HeldBy);
            Assert.Contains(started.Starts, s => (s.Entity, s.Kind, s.Name, s.Length) == (Crystal, CaptureItemKind.Routine, "s001", 10));
            for (int f = 2; f <= 4; f++) Assert.Contains(hold, rig.Rows[f].Gate!.Value.HeldBy);
            var ended = rig.Rows[5];
            Assert.DoesNotContain(hold, ended.Gate!.Value.HeldBy);
            Assert.Contains(ended.Ends, e => (e.Entity, e.Kind, e.Name, e.Why) == (Crystal, CaptureItemKind.Routine, "s001", MotionEndReason.Finished));
        }

        /// <summary>
        /// Two tasks with the same file, routine and caster but different targets are two tasks: when the shorter one runs
        /// out (4 frames, on the second update), the longer one (10 frames) still holds the gate until its own end.
        /// </summary>
        [Fact]
        public void SchedulerTasks_OnDifferentTargets_HoldTheGateUntilTheLastEnds()
        {
            var rig = Start();
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            rig.Frame();
            var scene = rig.Events.RunningScene!;
            uint tag = BitConverter.ToUInt32(Encoding.ASCII.GetBytes("s001"));
            scene.AddTask(scene.NewTaskId(), 30840, tag, Crystal, Crystal, 4);
            scene.AddTask(scene.NewTaskId(), 30840, tag, Crystal, Player, 10);
            for (int f = 0; f < 6; f++) rig.Frame();

            string hold = $"routine 0x{Crystal:X8} s001";
            Assert.Equal(2, rig.Rows[1].Gate!.Value.HeldBy.Count(h => h == hold));
            var firstEnded = rig.Rows[2];
            Assert.Single(firstEnded.Ends, e => (e.Entity, e.Kind, e.Name, e.Why) == (Crystal, CaptureItemKind.Routine, "s001", MotionEndReason.Finished));
            for (int f = 2; f <= 4; f++) Assert.Single(rig.Rows[f].Gate!.Value.HeldBy, h => h == hold);
            Assert.DoesNotContain(hold, rig.Rows[5].Gate!.Value.HeldBy);
        }

        /// <summary>A line that closes by itself (0x7F 0x34 n, then the prompt code) shows as <c>showing</c>, not a prompt.</summary>
        [Fact]
        public void TimedLine_IsShowing()
        {
            var rig = Start(message: Encoding.ASCII.GetBytes("The crystal hums.").Concat(new byte[] { 0x7F, 0x34, 0x02, 0x7F, 0x31, 0x00 }).ToArray());
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            var first = rig.Frame();
            Assert.Equal((CaptureDialogState.Showing, (int?)0), (first.Dialog!.Value.State, first.Dialog.Value.Message));
        }

        /// <summary>
        /// An event the server cancels (S2C 0x052) or a new event drops ends as <c>server</c>, on the frame it is dropped.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EventDroppedByTheServer_EndsAsServer(bool newEvent)
        {
            var rig = Start();
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            rig.Frame();
            if (newEvent) rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            else rig.Parser.Progression.CancelEventByServer();
            Assert.Equal((155, "server"), rig.Frame().EventEnd);
        }

        /// <summary>Cancel on the prompt, where the event allows it, ends the event as <c>player</c> at its 0x23.</summary>
        [Fact]
        public void PlayerCancelOnTheLine_EndsAsPlayer()
        {
            var rig = Start();
            rig.Settings.SetMode(CaptureAdvanceMode.Manual);
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            rig.Frame();
            rig.Events.CancelLine();
            do rig.Frame(); while (rig.Rows.Count < 60 && rig.Rows[^1].EventEnd == null);
            Assert.Equal((155, "player"), rig.Rows[^1].EventEnd);
        }

        /// <summary>
        /// An actor the event walks (an event pose with a walking speed) is listed in <c>moving</c> and holds the gate as
        /// <c>moving 0xID</c>, after its effect, until it stops.
        /// </summary>
        [Fact]
        public void ActorWalkedByTheEvent_IsMoving_AndHoldsTheGate()
        {
            var rig = Start();
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            rig.Frame();
            Assert.True(rig.Parser.World.TryGetByServerId(Crystal, out var crystal));
            crystal.EventPose = new EventPose(Vector3.Zero, 0, 2.5f);
            var walking = rig.Frame();
            Assert.Equal(new[] { Crystal }, walking.Moving);
            Assert.Equal(new[] { $"effect 0x{Crystal:X8} bind", $"moving 0x{Crystal:X8}" }, walking.Gate!.Value.HeldBy);

            crystal.EventPose = crystal.EventPose with { Speed = 0 };
            var stopped = rig.Frame();
            Assert.Empty(stopped.Moving);
            Assert.DoesNotContain($"moving 0x{Crystal:X8}", stopped.Gate!.Value.HeldBy);
        }

        /// <summary>A scene file: <c>c001</c>, a two-key route; <c>move</c> plays it over 60 frames; <c>fdo1</c> fades the scene to black over 60.</summary>
        private static EventSceneResource CaptureScene()
        {
            static byte[] Section(byte type, string name, byte[] payload)
            {
                int size = (16 + payload.Length + 15) / 16 * 16;
                var bytes = new byte[size];
                Encoding.ASCII.GetBytes(name.PadRight(4)).CopyTo(bytes, 0);
                BitConverter.GetBytes((uint)type | (uint)(size / 16) << 7).CopyTo(bytes, 4);
                payload.CopyTo(bytes, 16);
                return bytes;
            }
            static byte[] Routine(int total, byte op, int dwords, int duration, byte[] data)
            {
                var payload = new byte[0x30 + dwords * 4 + 8];
                BitConverter.GetBytes(0x40).CopyTo(payload, 0x14);
                BitConverter.GetBytes(total).CopyTo(payload, 0x1C);
                payload[0x30] = op;
                payload[0x31] = (byte)dwords;
                BitConverter.GetBytes((ushort)duration).CopyTo(payload, 0x36);
                data.CopyTo(payload, 0x38);
                payload[0x30 + dwords * 4 + 1] = 0x02; // the end marker, 00 02
                return payload;
            }
            var route = new byte[CameraRoute.HeaderSize + 2 * CameraRoute.KeySize];
            BitConverter.GetBytes((ushort)2).CopyTo(route, 0x10);
            for (int k = 0; k < 2; k++)
            {
                int at = CameraRoute.HeaderSize + k * CameraRoute.KeySize;
                BitConverter.GetBytes(k * 10f).CopyTo(route, at); // eye X
                BitConverter.GetBytes(350f).CopyTo(route, at + 12); // focal length
                BitConverter.GetBytes((float)k).CopyTo(route, at + 32); // time
            }
            var file = Section(0x01, "evte", new byte[16])
                .Concat(Section(0x06, "c001", route))
                .Concat(Section(0x07, "move", Routine(60, 0x04, 6, 60, Encoding.ASCII.GetBytes("c001"))))
                .Concat(Section(0x07, "fdo1", Routine(60, 0x0F, 3, 60, new byte[] { 0, 0, 0, 0x80 })))
                .Concat(Section(0x00, "end", Array.Empty<byte>()))
                .ToArray();
            return EventSceneResource.Parse(file);
        }

        /// <summary>
        /// The event camera moving and a scene fade running hold the gate (<c>camera</c>, <c>fade</c>) after the actors'
        /// items, and let it go once they end.
        /// </summary>
        [Theory]
        [InlineData("move", "camera")]
        [InlineData("fdo1", "fade")]
        public void CameraMoveAndFade_HoldTheGate_UntilTheyEnd(string routine, string hold)
        {
            var rig = Start();
            double now = 0;
            rig.Events.Presentation.Clock = () => now;
            rig.Parser.Progression.StartEvent(Crystal, 0x89, 0, 155, 0);
            rig.Frame();
            var resource = CaptureScene();
            rig.Events.Presentation.Play(1, resource, resource.Routines[routine], Vector3.Zero);
            now += 0.5;
            var during = rig.Frame();
            Assert.Equal(new[] { $"effect 0x{Crystal:X8} bind", hold }, during.Gate!.Value.HeldBy);
            now += 0.5; // the 60 frames are over
            Assert.DoesNotContain(hold, rig.Frame().Gate!.Value.HeldBy);
        }
    }
}
