// tests/Gordian.App.Tests/ViewModels/StateInspectorViewModelTests.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Gordian.App.ViewModels;
using Gordian.Core.Network;
using Gordian.Core.Network.Packets;
using Gordian.Core.World;
using Gordian.Engine.Sessions;
using Xunit;

namespace Gordian.App.Tests.ViewModels
{
    [Collection("StorageTests")]
    public sealed class StateInspectorViewModelTests : IDisposable
    {
        private readonly SessionRegistry _registry;
        private readonly StateInspectorViewModel _vm;

        public StateInspectorViewModelTests()
        {
            StateInspectorViewModel.UiDispatcher = a => a();
            _registry = new SessionRegistry();
            _vm = new StateInspectorViewModel(_registry);
        }

        public void Dispose()
        {
            _vm.Dispose();
            StateInspectorViewModel.UiDispatcher = null;
        }

        [Fact]
        public void InitialState_WithoutSession_HasSafeDefaults()
        {
            Assert.False(_vm.HasActiveSession);
            Assert.Equal("No Session", _vm.CharacterName);
            Assert.Equal(0, _vm.CurrentHp);
            Assert.Equal(0.0, _vm.HpPercent);
            Assert.Equal(0, _vm.TotalEntityCount);
            Assert.Empty(_vm.FilteredEntities);
        }

        [Fact]
        public void RegisterSession_AutoSelectsSessionAndPopulatesProperties()
        {
            var netManager = new SessionNetworkManager("127.0.0.1", 54230);
            var session = new CharacterSession("Cybin", 12345, "user1", netManager);

            _registry.RegisterSession(session);

            Assert.True(_vm.HasActiveSession);
            Assert.Equal("Cybin", _vm.CharacterName);
            Assert.Contains("12345", _vm.CharacterIdDisplay);
            Assert.Contains("127.0.0.1", _vm.ServerAddressDisplay);
        }

        [Fact]
        public void PlayerVitals_UpdateWhenEventFires()
        {
            var netManager = new SessionNetworkManager("127.0.0.1", 54230);
            var session = new CharacterSession("Cybin", 12345, "user1", netManager);
            _registry.RegisterSession(session);

            session.LocalPlayer.UpdateVitals(750, 320, 1500);

            Assert.Equal(750, _vm.CurrentHp);
            Assert.Equal(320, _vm.CurrentMp);
            Assert.Equal(1500, _vm.CurrentTp);
            Assert.Equal(0.5, _vm.TpPercent, 2);
            Assert.Contains("750", _vm.HpText);
            Assert.Contains("320", _vm.MpText);
        }

        [Fact]
        public void WorldEntity_Spawn_Filter_Despawn_CycleWorks()
        {
            var netManager = new SessionNetworkManager("127.0.0.1", 54230);
            var session = new CharacterSession("Cybin", 12345, "user1", netManager);
            _registry.RegisterSession(session);

            var mob = new WorldEntity(1001, 0x020, EntityType.Monster)
            {
                Name = "Forest Hare",
                Position = new Vector3(10f, 0f, 5f),
                Hpp = 100
            };

            var player = new WorldEntity(1002, 0x021, EntityType.Player)
            {
                Name = "Destin",
                Position = new Vector3(2f, 0f, 1f),
                Hpp = 100
            };

            session.World.UpsertEntity(mob);
            session.World.UpsertEntity(player);

            Assert.Equal(2, _vm.TotalEntityCount);
            Assert.Equal(2, _vm.FilteredEntities.Count);

            // Filter by Monster
            _vm.EntityTypeFilter = "Monster";
            Assert.Single(_vm.FilteredEntities);
            Assert.Equal("Forest Hare", _vm.FilteredEntities[0].Name);

            // Filter by Player
            _vm.EntityTypeFilter = "Player";
            Assert.Single(_vm.FilteredEntities);
            Assert.Equal("Destin", _vm.FilteredEntities[0].Name);

            // Reset filter and search by name
            _vm.EntityTypeFilter = "All";
            _vm.EntitySearchFilter = "Hare";
            Assert.Single(_vm.FilteredEntities);
            Assert.Equal("Forest Hare", _vm.FilteredEntities[0].Name);

            // Clear search filter and despawn mob
            _vm.EntitySearchFilter = string.Empty;
            session.World.RemoveEntity(1001);

            Assert.Equal(1, _vm.TotalEntityCount);
            Assert.Single(_vm.FilteredEntities);
            Assert.Equal("Destin", _vm.FilteredEntities[0].Name);
        }

        [Fact]
        public void EntityEvents_TouchNothingBoundAndQueueOneFlush()
        {
            var session = RegisterSession("Cybin", 12345);
            var hare = new WorldEntity(1001, 0x020, EntityType.Monster) { Name = "Forest Hare", Position = new Vector3(10f, 0f, 5f), Hpp = 100 };
            session.World.UpsertEntity(hare);
            var hareRow = _vm.FilteredEntities[0];

            // From here the "UI thread" runs only when the test drains the queue; world events stand for the packet thread.
            var ui = new Queue<Action>();
            StateInspectorViewModel.UiDispatcher = ui.Enqueue;
            int listChanges = 0, rowChanges = 0;
            _vm.FilteredEntities.CollectionChanged += (_, _) => listChanges++;
            hareRow.PropertyChanged += (_, _) => rowChanges++;

            hare.Hpp = 40;
            session.World.UpsertEntity(hare);
            session.World.UpsertEntity(hare);
            session.World.UpsertEntity(new WorldEntity(1002, 0x021, EntityType.Player) { Name = "Destin" });
            session.World.RemoveEntity(1001);

            // #859: nothing bound changed on the packet thread, and the burst is one queued flush.
            Assert.Equal(0, listChanges);
            Assert.Equal(0, rowChanges);
            Assert.Single(ui);
        }

        [Fact]
        public void Flush_AppliesSpawnsUpdatesAndDespawns()
        {
            var session = RegisterSession("Cybin", 12345);
            var hare = new WorldEntity(1001, 0x020, EntityType.Monster) { Name = "Forest Hare", Position = new Vector3(10f, 0f, 5f), Hpp = 100 };
            session.World.UpsertEntity(hare);
            session.World.UpsertEntity(new WorldEntity(1003, 0x022, EntityType.Monster) { Name = "Land Crab" });
            var hareRow = _vm.FilteredEntities[0];

            var ui = new Queue<Action>();
            StateInspectorViewModel.UiDispatcher = ui.Enqueue;
            hare.Position = new Vector3(20f, 0f, 5f);
            hare.Hpp = 40;
            session.World.UpsertEntity(hare);
            session.World.UpsertEntity(new WorldEntity(1002, 0x021, EntityType.Player) { Name = "Destin" });
            session.World.RemoveEntity(1003);
            while (ui.Count > 0) ui.Dequeue()();

            Assert.Equal(40, hareRow.Hpp);
            Assert.Equal(20f, hareRow.Position.X);
            Assert.Equal(new[] { "Forest Hare", "Destin" }, _vm.FilteredEntities.Select(e => e.Name));
            Assert.Equal(2, _vm.TotalEntityCount);
        }

        [Fact]
        public void WorldCleared_ThenSpawnsBeforeTheFlush_ShowsOnlyTheNewZone()
        {
            var session = RegisterSession("Cybin", 12345);
            session.World.UpsertEntity(new WorldEntity(1001, 0x020, EntityType.Monster) { Name = "Forest Hare" });

            var ui = new Queue<Action>();
            StateInspectorViewModel.UiDispatcher = ui.Enqueue;
            session.World.Clear();
            session.World.UpsertEntity(new WorldEntity(2001, 0x030, EntityType.Npc) { Name = "Rabid Wolf" });

            Assert.Single(_vm.FilteredEntities);
            Assert.Single(ui);
            ui.Dequeue()();

            Assert.Equal("Rabid Wolf", Assert.Single(_vm.FilteredEntities).Name);
            Assert.Equal(1, _vm.TotalEntityCount);
        }

        [Fact]
        public void SwitchingCharacter_StopsTheOldWorldFeedingTheList()
        {
            var first = RegisterSession("Cybin", 12345);
            var second = RegisterSession("Destin", 12346);
            Assert.Same(first, _vm.SelectedSession);
            first.World.UpsertEntity(new WorldEntity(1001, 0x020, EntityType.Monster) { Name = "Forest Hare" });

            _vm.SelectedSession = second;
            Assert.Empty(_vm.FilteredEntities);
            int hpChanges = 0;
            _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StateInspectorViewModel.CurrentHp)) hpChanges++; };

            first.World.UpsertEntity(new WorldEntity(1002, 0x021, EntityType.Monster) { Name = "Land Crab" });
            second.World.UpsertEntity(new WorldEntity(2001, 0x030, EntityType.Npc) { Name = "Rabid Wolf" });
            first.LocalPlayer.UpdateVitals(10, 10, 10);

            Assert.Equal("Rabid Wolf", Assert.Single(_vm.FilteredEntities).Name);
            Assert.Equal(0, hpChanges);
        }

        [Fact]
        public void ZoneClearQueuedBeforeACharacterSwitch_LeavesTheNewCharactersRows()
        {
            var first = RegisterSession("Cybin", 12345);
            var second = RegisterSession("Destin", 12346);
            second.World.UpsertEntity(new WorldEntity(2001, 0x030, EntityType.Npc) { Name = "Rabid Wolf" });

            var ui = new Queue<Action>();
            StateInspectorViewModel.UiDispatcher = ui.Enqueue;
            first.World.Clear();
            _vm.SelectedSession = second;
            while (ui.Count > 0) ui.Dequeue()();

            Assert.Equal("Rabid Wolf", Assert.Single(_vm.FilteredEntities).Name);
        }

        [Fact]
        public void OldWorldsClearStillRunningAfterASwitch_LeavesTheNewCharactersRows()
        {
            var first = RegisterSession("Cybin", 12345);
            var second = RegisterSession("Destin", 12346);
            second.World.UpsertEntity(new WorldEntity(2001, 0x030, EntityType.Npc) { Name = "Rabid Wolf" });

            var ui = new Queue<Action>();
            StateInspectorViewModel.UiDispatcher = ui.Enqueue;
            _vm.SelectedSession = second;

            // The first character zones on its packet thread while the switch runs: its WorldCleared handler was already
            // invoked (WorldState raises the event outside its lock), so it lands after the unhook.
            typeof(StateInspectorViewModel).GetMethod("OnWorldCleared", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(_vm, null);
            while (ui.Count > 0) ui.Dequeue()();

            Assert.Equal("Rabid Wolf", Assert.Single(_vm.FilteredEntities).Name);
        }

        private CharacterSession RegisterSession(string name, uint characterId)
        {
            var session = new CharacterSession(name, characterId, "user1", new SessionNetworkManager("127.0.0.1", 54230));
            _registry.RegisterSession(session);
            return session;
        }

        [Fact]
        public void MainWindowViewModel_ShowStateInspector_DefaultsTrueAndToggles()
        {
            using var mainVm = new MainWindowViewModel(_registry);

            Assert.True(mainVm.ShowStateInspector);
            Assert.NotNull(mainVm.StateInspector);

            mainVm.ShowStateInspector = false;
            Assert.False(mainVm.ShowStateInspector);
        }

        [Fact]
        public void DispatchLatencyText_DefaultsToPlaceholder()
        {
            Assert.Equal("-- µs", _vm.DispatchLatencyText);
            Assert.Equal("0.0 chunk/s", _vm.PacketsInRateText);
            Assert.Equal("0.0 chunk/s", _vm.PacketsOutRateText);
        }

        [Fact]
        public void EntityTableColumns_HaveValidInitialDefaultsAndSupportResizing()
        {
            Assert.Equal(55, _vm.ColWidthType.Value);
            Assert.Equal(65, _vm.ColWidthIndex.Value);
            Assert.Equal(95, _vm.ColWidthServerId.Value);
            Assert.Equal(160, _vm.ColWidthName.Value);
            Assert.Equal(65, _vm.ColWidthDist.Value);
            Assert.Equal(140, _vm.ColWidthCoords.Value);
            Assert.Equal(50, _vm.ColWidthHpp.Value);

            // User resizing column
            _vm.ColWidthName = new Avalonia.Controls.GridLength(200);
            Assert.Equal(200, _vm.ColWidthName.Value);

            // Test AdjustColumnWidth: expanding and sizing back down
            _vm.AdjustColumnWidth("Coords", 30.0);
            Assert.Equal(170, _vm.ColWidthCoords.Value);

            // Sizing back down
            _vm.AdjustColumnWidth("Coords", -50.0);
            Assert.Equal(120, _vm.ColWidthCoords.Value);

            // MinWidth clamping
            _vm.AdjustColumnWidth("Coords", -500.0);
            Assert.Equal(80, _vm.ColWidthCoords.Value);

            // MaxWidth clamping
            _vm.AdjustColumnWidth("Coords", 1000.0);
            Assert.Equal(350, _vm.ColWidthCoords.Value);

            // HPP sizing up and down
            _vm.AdjustColumnWidth("Hpp", 25.0);
            Assert.Equal(75, _vm.ColWidthHpp.Value);
            _vm.AdjustColumnWidth("Hpp", -30.0);
            Assert.Equal(45, _vm.ColWidthHpp.Value);
            _vm.AdjustColumnWidth("Hpp", -100.0);
            Assert.Equal(40, _vm.ColWidthHpp.Value); // clamped to min
        }

        [Fact]
        public void ExtendedTelemetry_DefaultProperties_Populated()
        {
            Assert.Equal("+0.0 MB/s", _vm.AllocationVelocityText);
            Assert.Equal("0.0% pause", _vm.GcPressureText);
            Assert.Equal("-- µs", _vm.SpatialQueryText);
            Assert.Equal("-- µs", _vm.DeadReckoningText);
            Assert.False(_vm.IsBenchmarking);
            Assert.NotNull(_vm.RunDeadReckoningBenchmarkCommand);
        }

        [Fact]
        public async System.Threading.Tasks.Task RunDeadReckoningBenchmarkCommand_ExecutesAndProducesOutput()
        {
            // Without session or with session, benchmark should run on synthetic entities or world
            Assert.True(_vm.RunDeadReckoningBenchmarkCommand.CanExecute(null));

            _vm.RunDeadReckoningBenchmarkCommand.Execute(null);

            // The command runs the 50 iterations in the background: wait for it to finish rather than a fixed delay, which
            // a slow CI runner can outlast (failed once on ubuntu-latest at 100 ms).
            var deadline = System.Diagnostics.Stopwatch.StartNew();
            while (_vm.IsBenchmarking && deadline.Elapsed < System.TimeSpan.FromSeconds(10))
            {
                await System.Threading.Tasks.Task.Delay(10, TestContext.Current.CancellationToken);
            }

            Assert.False(_vm.IsBenchmarking);
            Assert.Contains("iter", _vm.BenchmarkResultText);
            Assert.Contains("ents/s", _vm.BenchmarkResultText);
        }
    }
}
