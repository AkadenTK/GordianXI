// tests/Gordian.Engine.Tests/Events/EventDialogSoundTests.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Gordian.Core.Resources.Events;
using Gordian.Core.Resources.Tables;
using Gordian.Core.World;
using Gordian.Engine.Events;
using Gordian.Engine.Tests.Resources;
using Gordian.Engine.Ui;
using Gordian.Tests.Shared;
using Xunit;

namespace Gordian.Engine.Tests.Events
{
    /// <summary>
    /// The event dialog's page sound (#706): retail plays se15 when Confirm dismisses a message page waiting for it, the
    /// last one included, and nothing when a page opens.
    /// </summary>
    public class EventDialogSoundTests
    {
        private static readonly TimeSpan Frame = TimeSpan.FromSeconds(1.0 / 60);
        private const uint Actor = 0x010F0061;

        private static byte[] Ref(int index) => new[] { (byte)(0x8000 | index), (byte)((0x8000 | index) >> 8) };

        /// <summary>
        /// An NPC event of two prompted pages: 1D msg 0 ; 23 (wait for the page) ; 1D msg 0 ; 23 ; 21 (end). Returns the
        /// controller with the event started and its first page waiting, and the cues its menus raise.
        /// </summary>
        private static (EventDialogController Controller, List<StockUiSoundCue> Cues) StartTwoPageEvent()
        {
            var code = new byte[] { 0x1D }.Concat(Ref(0)).Concat(new byte[] { 0x23, 0x1D }).Concat(Ref(0))
                .Concat(new byte[] { 0x23, 0x21 }).ToArray();
            var script = EventDatBuilder.Build((Actor, new ushort[] { 155 }, new ushort[] { 0 }, new uint[] { 0 }, code));
            var dialog = ZoneDialogTableTests.BuildDialogDat(Encoding.ASCII.GetBytes("The residential area is up ahead.").Concat(new byte[] { 0x7F, 0x31, 0x00 }).ToArray());
            var parser = new Gordian.Core.Network.PacketParser(new Gordian.Core.Config.SessionProfile(), (_, _) => System.Threading.Tasks.Task.CompletedTask);
            var controller = new EventDialogController(id => id == ZoneEventScript.GetFileId(0) ? script : id == ZoneDialogTable.GetFileId(0) ? dialog : null);
            var menus = new StockUiMenuController();
            var cues = new List<StockUiSoundCue>();
            menus.SoundCue += cues.Add;
            controller.Attach(parser.Progression, parser.ProgressionModule, parser.World, parser.LocalPlayer, new StockUiChat(), menus, () => "Gauge");
            parser.World.UpsertEntity(new WorldEntity(Actor, (ushort)(Actor & 0x3FF), EntityType.Npc));

            parser.Progression.StartEvent(Actor, 0x60, 0, 155, 0);
            for (int i = 0; i < 60 && !controller.IsWaitingForConfirm; i++) controller.Tick(Frame);
            Assert.True(controller.IsWaitingForConfirm);
            return (controller, cues);
        }

        [Fact]
        public void APageOpening_PlaysNothing()
        {
            var (_, cues) = StartTwoPageEvent();
            Assert.Empty(cues);
        }

        [Fact]
        public void Confirm_OnAWaitingPage_PlaysMessageDismiss()
        {
            var (controller, cues) = StartTwoPageEvent();
            controller.Confirm();
            Assert.Equal(new[] { StockUiSoundCue.MessageDismiss }, cues);
        }

        [Fact]
        public void Confirm_WithNoPageWaiting_PlaysNothing()
        {
            // The page closed, and the next one opens only at the next tick.
            var (controller, cues) = StartTwoPageEvent();
            controller.Confirm();
            cues.Clear();
            controller.Confirm();
            Assert.Empty(cues);
        }

        [Fact]
        public void Confirm_OnTheLastPage_PlaysMessageDismiss_AndTheEndPlaysNothing()
        {
            var (controller, cues) = StartTwoPageEvent();
            controller.Confirm();
            for (int i = 0; i < 60 && !controller.IsWaitingForConfirm; i++) controller.Tick(Frame);
            Assert.True(controller.IsWaitingForConfirm);
            cues.Clear();

            controller.Confirm();
            for (int i = 0; i < 60 && controller.IsActive; i++) controller.Tick(Frame);
            Assert.False(controller.IsActive);
            Assert.Equal(new[] { StockUiSoundCue.MessageDismiss }, cues);
        }

        [Fact]
        public void CancelLine_OnAWaitingPage_PlaysNothing()
        {
            // Retail's sound for Cancel on a page was not checked (#706), so a cancelled page stays silent.
            var (controller, cues) = StartTwoPageEvent();

            controller.CancelLine();
            Assert.False(controller.IsWaitingForConfirm);
            Assert.Empty(cues);
        }
    }
}
