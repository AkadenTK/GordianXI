// tests/Gordian.App.Tests/ViewModels/MainWindowViewModelThreadingTests.cs
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Gordian.App.ViewModels;
using Gordian.Core.Config;
using Gordian.Core.Network;
using Gordian.Core.Profiles;
using Gordian.Engine.Sessions;
using Xunit;

namespace Gordian.App.Tests.ViewModels
{
    /// <summary>Runs alone: the headless session owns Avalonia's process-wide UI dispatcher while it runs.</summary>
    [CollectionDefinition("Main window view model UI thread", DisableParallelization = true)]
    public sealed class MainWindowViewModelThreadingCollection;

    /// <summary>
    /// A login registers its session from the launch task, off the UI thread (#859). What the main window binds changes
    /// only once the UI thread runs, and then on that thread alone.
    /// </summary>
    [Collection("Main window view model UI thread")]
    public sealed class MainWindowViewModelThreadingTests : IDisposable
    {
        private readonly string _profilesDir = Path.Combine(Path.GetTempPath(), "GordianApp_Test_" + Guid.NewGuid().ToString("N"));
        private readonly SessionRegistry _registry = new SessionRegistry();

        public MainWindowViewModelThreadingTests()
        {
            Directory.CreateDirectory(_profilesDir);
            GordianStorage.ProfilesDirectory = _profilesDir;
        }

        public void Dispose()
        {
            _registry.Dispose();
            GordianStorage.ProfilesDirectory = null!;
            if (Directory.Exists(_profilesDir)) Directory.Delete(_profilesDir, true);
        }

        [Fact]
        public async Task SessionRegisteredOnAWorkerThread_ChangesTheWindowOnlyOnTheUiThread()
        {
            await using var app = HeadlessUnitTestSession.StartNew(typeof(Application));
            await app.Dispatch(() =>
            {
                int uiThread = Environment.CurrentManagedThreadId;
                using var vm = new MainWindowViewModel(_registry);
                var bindingThreads = new ConcurrentBag<int>();
                vm.Controls.Bindings.CollectionChanged += (_, _) => bindingThreads.Add(Environment.CurrentManagedThreadId);
                var profile = new ProfileItemViewModel(new AccountProfile { ProfileName = "LiveChar", Username = "live_user" }, _registry);
                vm.Profiles.Add(profile);
                var statusThreads = new ConcurrentBag<int>();
                profile.PropertyChanged += (_, _) => statusThreads.Add(Environment.CurrentManagedThreadId);

                var net = new SessionNetworkManager("127.0.0.1", 54231) { CurrentState = SessionState.ActiveInWorld };
                var session = new CharacterSession("LiveChar", 500, "live_user", net);
                Task.Run(() => _registry.RegisterSession(session)).Wait(TestContext.Current.CancellationToken);

                Assert.Empty(bindingThreads);
                Assert.Empty(statusThreads);

                Dispatcher.UIThread.RunJobs();

                // The online light comes on, and the Controls page follows the console onto the new character.
                Assert.Equal("Online", profile.StatusText);
                Assert.Same(session, vm.Console.SelectedSession);
                Assert.NotEmpty(statusThreads);
                Assert.NotEmpty(bindingThreads);
                Assert.All(statusThreads.Concat(bindingThreads), thread => Assert.Equal(uiThread, thread));
            }, TestContext.Current.CancellationToken);
        }
    }
}
