// src/Gordian.Core/Resources/Vfs/VirtualFileSystem.cs
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Gordian.Core.Diagnostics;
using Gordian.Core.Resources.Vfs.Models;

namespace Gordian.Core.Resources.Vfs
{
    /// <summary>
    /// Master coordinator for the GordianXI Modular Virtual File System.
    /// Directs asset queries across modern asset packs (glTF/PBR/Audio), legacy DAT overlays,
    /// and the genuine base game install with prioritized caching and hot-reloading support.
    /// </summary>
    public sealed class VirtualFileSystem : IVirtualFileSystem
    {
        private readonly object _lock = new();
        private string _baseGameDirectory = string.Empty;
        private string _resourcesDirectory = string.Empty;
        private bool _isEnabled = true;
        private VfsConfig _config = new();

        private readonly List<DatOverlayPack> _activeDatPacks = new();
        private readonly List<ModernAssetPack> _activeAssetPacks = new();

        private readonly ConcurrentDictionary<string, ResolvedAsset> _datResolutionCache = new(StringComparer.Ordinal);
        private readonly ConcurrentDictionary<string, ResolvedAsset> _assetResolutionCache = new(StringComparer.Ordinal);

        private readonly object _watcherLock = new();
        private VfsHotReloadWatcher? _hotReloadWatcher;
        private bool _disposed;

        public string BaseGameDirectory => _baseGameDirectory;
        public string ResourcesDirectory => _resourcesDirectory;

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled != value)
                {
                    _isEnabled = value;
                    ClearCache();
                    OnReloaded?.Invoke();
                }
            }
        }

        public IReadOnlyList<DatOverlayPack> ActiveDatPacks
        {
            get
            {
                lock (_lock) { return _activeDatPacks.ToList(); }
            }
        }

        public IReadOnlyList<ModernAssetPack> ActiveAssetPacks
        {
            get
            {
                lock (_lock) { return _activeAssetPacks.ToList(); }
            }
        }

        public event Action? OnReloaded;

        public VirtualFileSystem() { }

        public VirtualFileSystem(string baseGameDirectory, string? resourcesDirectory = null)
        {
            Initialize(baseGameDirectory, resourcesDirectory);
        }

        public void Initialize(string baseGameDirectory, string? resourcesDirectory = null)
        {
            _baseGameDirectory = baseGameDirectory ?? string.Empty;

            if (string.IsNullOrWhiteSpace(resourcesDirectory))
            {
                // Default to 'resources' directory next to application base
                _resourcesDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "resources");
            }
            else
            {
                _resourcesDirectory = resourcesDirectory;
            }

            // A second Initialize may point at another resources folder: the next Reload reads and watches that one instead.
            lock (_lock)
            {
                _config = new VfsConfig();
                _savedConfig = null;
            }
            lock (_watcherLock)
            {
                _hotReloadWatcher?.Dispose();
                _hotReloadWatcher = null;
            }

            EnsureDirectoriesExist();
            Reload();
        }

        private void EnsureDirectoriesExist()
        {
            if (string.IsNullOrWhiteSpace(_resourcesDirectory)) return;

            try
            {
                string datsDir = Path.Combine(_resourcesDirectory, "dats");
                string assetsDir = Path.Combine(_resourcesDirectory, "assets");

                if (!Directory.Exists(datsDir)) Directory.CreateDirectory(datsDir);
                if (!Directory.Exists(assetsDir)) Directory.CreateDirectory(assetsDir);
            }
            catch (Exception ex)
            {
                GordianLog.Warn(LogCategories.Vfs, $"Could not create resources directory scaffolding: {ex.Message}");
            }
        }

        /// <summary>
        /// Re-reads <c>vfs.json</c>, re-discovers and re-mounts the packs, starts or stops the hot reload watcher to
        /// match <c>hotReload</c> (#382: the switch takes effect without a restart), and raises <see cref="OnReloaded"/>.
        /// </summary>
        public void Reload() => Reload(retry: false);

        /// <param name="retry">True for the retry of a <c>vfs.json</c> that could not be read, which keeps counting its tries; any other reload starts afresh.</param>
        private void Reload(bool retry)
        {
            lock (_lock)
            {
                if (!retry) _configRetries = 0;
                ReloadLocked();
            }

            UpdateHotReload();
            OnReloaded?.Invoke();
        }

        private void ReloadLocked()
        {
            ClearCache();
            _activeDatPacks.Clear();
            _activeAssetPacks.Clear();
            StopConfigRetry();

            if (string.IsNullOrWhiteSpace(_resourcesDirectory) || !Directory.Exists(_resourcesDirectory))
            {
                _configLoad = VfsConfigLoad.Missing;
                GordianLog.Info(LogCategories.Vfs, "No resources directory mounted. Running in base game passthrough mode.");
                return;
            }

            string configPath = Path.Combine(_resourcesDirectory, ConfigFileName);
            var load = VfsConfig.Load(configPath, out var loaded);
            bool usable = load is VfsConfigLoad.Loaded or VfsConfigLoad.Missing;
            // A file that cannot be read or parsed keeps the settings last read from it or saved to it (#1621).
            _config = usable ? loaded : _savedConfig ?? _config;
            _savedConfig = null;
            _reloadPending = false;
            _isEnabled = _config.Enabled;

            string datsRoot = Path.Combine(_resourcesDirectory, "dats");
            string assetsRoot = Path.Combine(_resourcesDirectory, "assets");

            bool configUpdated = SyncWithPackFolders(_config);
            bool saveFailed = usable && configUpdated && !SaveOwnConfig(_config, configPath);
            _configLoad = load;
            if (saveFailed || load == VfsConfigLoad.Unreadable)
            {
                ScheduleConfigRetry();
            }

            // 1. Mount enabled DAT overlay packs
            foreach (var entry in _config.Dats.Where(d => d.Enabled).OrderByDescending(d => d.Priority))
            {
                string packPath = Path.Combine(datsRoot, entry.Id);
                if (Directory.Exists(packPath))
                {
                    var datPack = new DatOverlayPack(entry.Id, packPath, entry.Priority);
                    if (datPack.Mount())
                    {
                        _activeDatPacks.Add(datPack);
                    }
                }
            }

            // 2. Mount enabled modern asset packs
            foreach (var entry in _config.Assets.Where(a => a.Enabled).OrderByDescending(a => a.Priority))
            {
                string packPath = Path.Combine(assetsRoot, entry.Id);
                if (Directory.Exists(packPath))
                {
                    var assetPack = new ModernAssetPack(entry.Id, packPath, entry.Priority);
                    if (assetPack.Mount())
                    {
                        _activeAssetPacks.Add(assetPack);
                    }
                }
            }

            GordianLog.Info(LogCategories.Vfs, $"VFS Reloaded: {_activeDatPacks.Count} active DAT packs, {_activeAssetPacks.Count} active Asset packs.");
        }

        /// <summary>
        /// Wait between looks at a <c>vfs.json</c> that could not be read or saved (#1621). Another program that saves or
        /// reads it is normally done well within one wait. Internal so tests can shorten it.
        /// </summary>
        internal TimeSpan ConfigRetryDelay { get; set; } = TimeSpan.FromMilliseconds(500);

        /// <summary>Looks at a <c>vfs.json</c> in use before the VFS leaves it to the next reload: 30 s of <see cref="ConfigRetryDelay"/>.</summary>
        internal const int MaxConfigRetries = 60;

        private Timer? _configRetryTimer;
        private int _configRetries;

        /// <summary>What the last reload found. After <see cref="VfsConfigLoad.Unreadable"/> a retry must reload and not only save.</summary>
        private VfsConfigLoad _configLoad = VfsConfigLoad.Missing;

        /// <inheritdoc />
        public VfsConfigLoad ConfigLoad
        {
            get
            {
                lock (_lock) { return _configLoad; }
            }
        }

        /// <summary>
        /// Looks at <c>vfs.json</c> again shortly, as another program had it open (#1621): on Windows a save fails while
        /// one reads the file, and nothing else would add a discovered pack to it. Called under <see cref="_lock"/>.
        /// </summary>
        private void ScheduleConfigRetry()
        {
            StopConfigRetry();
            if (_disposed) return;
            if (_configRetries >= MaxConfigRetries)
            {
                GordianLog.Warn(LogCategories.Vfs, "vfs.json is still in use, does not parse or cannot be written: leaving it to the next reload.");
                return;
            }

            if (_configRetries == 0)
            {
                GordianLog.Info(LogCategories.Vfs, $"Trying vfs.json again every {ConfigRetryDelay.TotalMilliseconds:0} ms, up to {MaxConfigRetries} times.");
            }
            _configRetries++;
            _configRetryTimer = new Timer(OnConfigRetry, null, ConfigRetryDelay, Timeout.InfiniteTimeSpan);
        }

        /// <summary>Drops a pending retry. Called under <see cref="_lock"/>.</summary>
        private void StopConfigRetry()
        {
            _configRetryTimer?.Dispose();
            _configRetryTimer = null;
        }

        /// <summary>
        /// Tries again what failed. A file that could not be read is reloaded once it can be. A failed save is only saved
        /// again, onto the file as it is now, so a file that can never be written does not re-mount the packs each time.
        /// </summary>
        private void OnConfigRetry(object? state)
        {
            try
            {
                RetryConfig();
            }
            catch (Exception ex)
            {
                // On a timer thread an exception would end the client, such as when a pack folder goes away while it is listed.
                GordianLog.Error(LogCategories.Vfs, "Trying vfs.json again failed: leaving it to the next reload.", ex);
            }
        }

        private void RetryConfig()
        {
            lock (_lock)
            {
                if (_disposed || _configRetryTimer == null) return; // a reload or a Save got there first

                string configPath = Path.Combine(_resourcesDirectory, ConfigFileName);
                var load = VfsConfig.Load(configPath, out var config, retry: true);
                if (load is VfsConfigLoad.Unreadable or VfsConfigLoad.Invalid)
                {
                    ScheduleConfigRetry(); // a file that does not parse may be half written
                    return;
                }
                StopConfigRetry();

                if (_configLoad != VfsConfigLoad.Unreadable)
                {
                    if (SyncWithPackFolders(config) && !SaveOwnConfig(config, configPath, retry: true))
                    {
                        ScheduleConfigRetry();
                        return;
                    }
                    // The player may have edited the file since it was mounted, so the watcher must not take this save for ours.
                    _ownConfigText = null;
                    GordianLog.Info(LogCategories.Vfs, "vfs.json is free again: the packs found are in it.");
                    return;
                }
            }

            GordianLog.Info(LogCategories.Vfs, "vfs.json can be read again: re-mounting packs.");
            Reload(retry: true);
        }

        /// <summary>Adds the packs found in the resources folder to <paramref name="config"/>, switched off; true when it changed.</summary>
        private bool SyncWithPackFolders(VfsConfig config) =>
            config.SyncDiscoveredPacks(DiscoverPacks(Path.Combine(_resourcesDirectory, "dats")),
                                       DiscoverPacks(Path.Combine(_resourcesDirectory, "assets")));

        private static List<string> DiscoverPacks(string rootDirectory)
        {
            var result = new List<string>();
            if (Directory.Exists(rootDirectory))
            {
                foreach (var dir in Directory.EnumerateDirectories(rootDirectory))
                {
                    string folderName = Path.GetFileName(dir);
                    if (!folderName.StartsWith('.'))
                    {
                        result.Add(folderName);
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// Starts the hot reload watcher when <c>hotReload</c> is on and it is not running, and stops it when the switch
        /// is off (#382). Runs after every reload, so the switch takes effect when <c>vfs.json</c> is saved with it off
        /// (the running watcher sees that save), from the Mods page, or with Reload DATs. Switching it on by editing
        /// <c>vfs.json</c> by hand needs Reload DATs: no watcher is running to see that edit. Called from the watcher's
        /// own callback too; disposing it there is safe (its timer and file watchers do not wait for the callback).
        /// </summary>
        private void UpdateHotReload()
        {
            lock (_watcherLock)
            {
                bool wanted = !_disposed && _config.HotReload &&
                              !string.IsNullOrWhiteSpace(_resourcesDirectory) && Directory.Exists(_resourcesDirectory);
                if (wanted == (_hotReloadWatcher != null))
                {
                    return;
                }

                if (!wanted)
                {
                    _hotReloadWatcher?.Dispose();
                    _hotReloadWatcher = null;
                    GordianLog.Info(LogCategories.Vfs, "Hot reload switched off in vfs.json: no longer watching the packs.");
                    return;
                }

                StartHotReload();
            }
        }

        private void StartHotReload()
        {
            _hotReloadWatcher = new VfsHotReloadWatcher();
            _hotReloadWatcher.WatchDirectory(Path.Combine(_resourcesDirectory, "dats"));
            _hotReloadWatcher.WatchDirectory(Path.Combine(_resourcesDirectory, "assets"));
            // Pack toggles and priorities take effect when vfs.json is saved (#374).
            _hotReloadWatcher.WatchFile(_resourcesDirectory, ConfigFileName);

            // Every settled burst of changes re-mounts the packs (#374): a pack copied in or removed, a file added to,
            // replaced in or deleted from a mounted pack (each pack indexes its files when mounted, so a cache clear alone
            // missed added files and kept resolving deleted ones), or vfs.json edited. Reload raises OnReloaded, and the
            // resource manager drops every cache built from the DATs.
            _hotReloadWatcher.OnChanged += HandleWatchedChanges;
        }

        /// <summary>Re-mounts the packs for a settled burst of changes, unless it is only this VFS's own save of vfs.json.</summary>
        internal void HandleWatchedChanges(IReadOnlyList<string> paths)
        {
            lock (_lock)
            {
                if (IsOwnConfigWrite(paths))
                {
                    return;
                }
                // Something else changed, so a later vfs.json with our old text in it is an edit put back, not our save.
                _ownConfigText = null;
            }
            GordianLog.Info(LogCategories.Vfs, $"Hot-reload triggered by {paths.Count} change(s): re-mounting packs.");
            Reload();
        }

        public const string ConfigFileName = "vfs.json";

        /// <inheritdoc />
        public bool HotReload => _config.HotReload;

        /// <inheritdoc />
        public bool SavedEnabled
        {
            get
            {
                lock (_lock) { return (_savedConfig ?? _config).Enabled; }
            }
        }

        /// <inheritdoc />
        public bool IsReloadPending
        {
            get
            {
                lock (_lock) { return _reloadPending; }
            }
        }

        /// <summary>
        /// <c>vfs.json</c> as a Save wrote it (#382), listed by <see cref="GetPacks"/> until a
        /// reload mounts it; null after every reload.
        /// </summary>
        private VfsConfig? _savedConfig;

        /// <summary>True when <see cref="_savedConfig"/> would mount something different from what is mounted.</summary>
        private bool _reloadPending;

        /// <summary>True while the hot reload watcher runs (<c>hotReload</c> on and the resources folder present).</summary>
        public bool IsHotReloadActive
        {
            get
            {
                lock (_watcherLock) { return _hotReloadWatcher != null; }
            }
        }

        /// <inheritdoc />
        public IReadOnlyList<VfsPackInfo> GetPacks()
        {
            List<(VfsPackKind Kind, VfsPackEntry Entry, string Path, int? MountedCount)> snapshot = new();
            bool vfsOn;
            lock (_lock)
            {
                vfsOn = _isEnabled;
                var listed = _savedConfig ?? _config;
                Snapshot(VfsPackKind.Dat, listed.Dats, "dats", _activeDatPacks.Select(p => (p.Id, p.FileCount)));
                Snapshot(VfsPackKind.Asset, listed.Assets, "assets", _activeAssetPacks.Select(p => (p.Id, p.FileCount)));
            }

            // Counting an unmounted pack's files walks its folder: done outside the lock, which DAT reads take.
            var result = new List<VfsPackInfo>(snapshot.Count);
            foreach (var (kind, entry, path, mountedCount) in snapshot)
            {
                bool present = Directory.Exists(path);
                int count = mountedCount ?? (present ? CountPackFiles(path) : 0);
                result.Add(new VfsPackInfo(kind, entry.Id, entry.Enabled, entry.Priority, count, present, vfsOn && mountedCount.HasValue));
            }
            return result;

            void Snapshot(VfsPackKind kind, List<VfsPackEntry> entries, string folder, IEnumerable<(string Id, int Count)> mounted)
            {
                var mountedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var (id, count) in mounted) mountedCounts.TryAdd(id, count);
                string root = string.IsNullOrWhiteSpace(_resourcesDirectory) ? string.Empty : Path.Combine(_resourcesDirectory, folder);
                // Highest priority first; equal priorities keep their vfs.json order (OrderByDescending is stable).
                foreach (var entry in entries.OrderByDescending(e => e.Priority))
                {
                    var copy = new VfsPackEntry { Id = entry.Id, Enabled = entry.Enabled, Priority = entry.Priority };
                    string path = root.Length == 0 ? string.Empty : Path.Combine(root, entry.Id);
                    snapshot.Add((kind, copy, path, mountedCounts.TryGetValue(entry.Id, out int c) ? c : null));
                }
            }
        }

        /// <summary>The files in a pack folder, as a mount would index them (hidden files and desktop.ini left out).</summary>
        private static int CountPackFiles(string packPath)
        {
            try
            {
                int count = 0;
                foreach (var file in Directory.EnumerateFiles(packPath, "*", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileName(file);
                    if (!name.StartsWith('.') && !name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) count++;
                }
                return count;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                GordianLog.Warn(LogCategories.Vfs, $"Could not count the files in pack folder {packPath}: {ex.Message}");
                return 0;
            }
        }

        /// <inheritdoc />
        public bool SaveSettings(VfsSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            if (string.IsNullOrWhiteSpace(_resourcesDirectory) || !Directory.Exists(_resourcesDirectory))
            {
                GordianLog.Warn(LogCategories.Vfs, "No resources directory mounted: the mod settings were not saved.");
                return false;
            }

            string configPath = Path.Combine(_resourcesDirectory, ConfigFileName);
            lock (_lock)
            {
                // Start from the file as it is now (a hand edit since the page opened is kept for anything the page
                // does not set) and from the pack folders on disk, then apply the page's switches and order.
                var load = VfsConfig.Load(configPath, out var config);
                if (load == VfsConfigLoad.Unreadable)
                {
                    return false; // saving now would drop what the page does not show
                }
                if (load == VfsConfigLoad.Invalid && !KeepBrokenConfig(configPath))
                {
                    return false;
                }
                SyncWithPackFolders(config);
                config.ApplySettings(settings);
                if (!SaveOwnConfig(config, configPath))
                {
                    return false;
                }
                StopConfigRetry(); // this save holds the discovered packs too
                _savedConfig = config; // what a reload mounts if it cannot read the file back (#1621)

                if (!config.HotReload)
                {
                    // Hot reload off (#382, round 1): the packs stay as mounted until Reload DATs or the next start.
                    // The switch itself takes effect now: the watcher stops below.
                    _config.HotReload = false;
                    _reloadPending = !SameMounts(config, _config);
                }
            }

            if (!settings.HotReload)
            {
                UpdateHotReload();
                GordianLog.Info(LogCategories.Vfs, IsReloadPending
                    ? "Mod settings saved to vfs.json; hot reload is off, so the pack changes wait for Reload DATs."
                    : "Mod settings saved to vfs.json; the mounted packs already match it.");
                return true;
            }

            GordianLog.Info(LogCategories.Vfs, "Mod settings saved to vfs.json: reloading the packs.");
            Reload();
            return true;
        }

        /// <summary>Copies a <c>vfs.json</c> that does not parse to <c>vfs.json.bad</c> before a Save replaces it, as the other settings files do (#358); false when it could not be copied.</summary>
        private static bool KeepBrokenConfig(string configPath)
        {
            string badPath = configPath + ".bad";
            try
            {
                File.Copy(configPath, badPath, overwrite: true);
                GordianLog.Warn(LogCategories.Vfs, $"vfs.json does not parse and is being replaced; the old text is in {badPath}.");
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                GordianLog.Warn(LogCategories.Vfs, $"Could not copy the broken vfs.json to {badPath}, so it is not replaced: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// True when a reload of <paramref name="saved"/> would mount what <paramref name="live"/> mounted: the same VFS
        /// switch and the same switched-on packs in the same priority order.
        /// </summary>
        private static bool SameMounts(VfsConfig saved, VfsConfig live)
        {
            return saved.Enabled == live.Enabled &&
                   Order(saved.Dats).SequenceEqual(Order(live.Dats), StringComparer.OrdinalIgnoreCase) &&
                   Order(saved.Assets).SequenceEqual(Order(live.Assets), StringComparer.OrdinalIgnoreCase);

            static IEnumerable<string> Order(List<VfsPackEntry> entries) =>
                entries.Where(e => e.Enabled).OrderByDescending(e => e.Priority).Select(e => e.Id);
        }

        /// <summary>
        /// The text of vfs.json as this VFS last saved it (null when it has not saved it, or another change has been
        /// handled since). It is the text that was written, never read back from the file: a save by the player between
        /// the write and the read would be taken for our own and ignored (#1382). Compared by content, not by
        /// the last-write time: a save by the player within the same file-system clock tick as ours has the same
        /// time stamp, and was taken for our own.
        /// </summary>
        private string? _ownConfigText;

        /// <summary>
        /// Writes vfs.json and remembers its text, so the watcher does not reload a second time for our own save. False
        /// when the file could not be written. Called under <see cref="_lock"/>.
        /// </summary>
        private bool SaveOwnConfig(VfsConfig config, string configPath, bool retry = false)
        {
            ConfigWriting?.Invoke();
            bool saved = config.TrySave(configPath, out string text, retry);
            _ownConfigText = saved ? text : null;
            if (saved) ConfigWritten?.Invoke();
            return saved;
        }

        /// <summary>Test hook: runs right before this VFS writes vfs.json, where another program can have it open (#1621).</summary>
        internal Action? ConfigWriting { get; set; }

        /// <summary>Test hook: runs right after this VFS wrote vfs.json, where another program's save can land (#1382).</summary>
        internal Action? ConfigWritten { get; set; }

        /// <summary>True when the only change is vfs.json and it still holds exactly what this VFS wrote itself.</summary>
        private bool IsOwnConfigWrite(IReadOnlyList<string> paths)
        {
            foreach (var path in paths)
            {
                if (!string.Equals(Path.GetFileName(path), ConfigFileName, StringComparison.OrdinalIgnoreCase)) return false;
            }
            string configPath = Path.Combine(_resourcesDirectory, ConfigFileName);
            try
            {
                return _ownConfigText != null && File.Exists(configPath) && File.ReadAllText(configPath) == _ownConfigText;
            }
            catch (IOException)
            {
                return false;
            }
        }

        /// <summary>
        /// Resolves a legacy DAT path through the prioritized VFS pipeline:
        /// 1. Active Modern Asset Packs (DAT Aliases e.g. .glb replacing .DAT)
        /// 2. Active DAT Overlay Packs (by descending priority)
        /// 3. Genuine Base Game Installation
        /// </summary>
        public bool TryResolveDat(string relativePath, out ResolvedAsset? resolved)
        {
            string key = VfsPathNormalizer.Normalize(relativePath);
            if (string.IsNullOrEmpty(key))
            {
                resolved = null;
                return false;
            }

            if (_datResolutionCache.TryGetValue(key, out resolved))
            {
                return true;
            }

            if (_isEnabled)
            {
                lock (_lock)
                {
                    // 1. Check Modern Asset Packs for DAT Aliases (e.g. .glb overrides .DAT)
                    foreach (var pack in _activeAssetPacks)
                    {
                        if (pack.TryResolveDatAlias(key, out string physicalPath))
                        {
                            var category = ClassifyAsset(physicalPath);
                            resolved = new ResolvedAsset(key, physicalPath, pack.Id, category, isOverride: true);
                            _datResolutionCache[key] = resolved;
                            return true;
                        }
                    }

                    // 2. Check DAT Overlay Packs (Priority order)
                    foreach (var pack in _activeDatPacks)
                    {
                        if (pack.TryResolve(key, out string physicalPath))
                        {
                            resolved = new ResolvedAsset(key, physicalPath, pack.Id, AssetCategory.Dat, isOverride: true);
                            _datResolutionCache[key] = resolved;
                            return true;
                        }
                    }
                }
            }

            // 3. Fallback to genuine base game install
            if (!string.IsNullOrEmpty(_baseGameDirectory))
            {
                string basePhysical = Path.Combine(_baseGameDirectory, key.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(basePhysical))
                {
                    resolved = new ResolvedAsset(key, basePhysical, "BaseGame", AssetCategory.Dat, isOverride: false);
                    _datResolutionCache[key] = resolved;
                    return true;
                }
            }

            resolved = null;
            return false;
        }

        /// <summary>
        /// Resolves an asset within the active modern asset packs.
        /// </summary>
        public bool TryResolveAsset(string relativeAssetPath, out ResolvedAsset? resolved)
        {
            string key = VfsPathNormalizer.Normalize(relativeAssetPath);
            if (string.IsNullOrEmpty(key))
            {
                resolved = null;
                return false;
            }

            if (_assetResolutionCache.TryGetValue(key, out resolved))
            {
                return true;
            }

            if (_isEnabled)
            {
                lock (_lock)
                {
                    foreach (var pack in _activeAssetPacks)
                    {
                        if (pack.TryResolveAsset(key, out string physicalPath))
                        {
                            var category = ClassifyAsset(physicalPath);
                            resolved = new ResolvedAsset(key, physicalPath, pack.Id, category, isOverride: true);
                            _assetResolutionCache[key] = resolved;
                            return true;
                        }
                    }
                }
            }

            resolved = null;
            return false;
        }

        /// <summary>
        /// Attempts to resolve an Item ID model override from active modern asset packs.
        /// </summary>
        public bool TryResolveItemModel(uint itemId, out ResolvedAsset? resolved, out string? materialVariant)
        {
            resolved = null;
            materialVariant = null;

            if (!_isEnabled) return false;

            lock (_lock)
            {
                foreach (var pack in _activeAssetPacks)
                {
                    if (pack.TryResolveItemOverride(itemId, out var entry, out string physicalModelPath))
                    {
                        materialVariant = entry?.MaterialVariant;
                        string key = VfsPathNormalizer.Normalize(entry?.Model);
                        resolved = new ResolvedAsset(key, physicalModelPath, pack.Id, AssetCategory.Model, isOverride: true);
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Attempts to resolve a Zone ID asset (terrain, collision, skybox) from active modern asset packs.
        /// </summary>
        public bool TryResolveZoneAsset(ushort zoneId, string assetType, out ResolvedAsset? resolved)
        {
            resolved = null;
            if (!_isEnabled) return false;

            lock (_lock)
            {
                foreach (var pack in _activeAssetPacks)
                {
                    if (pack.TryResolveZoneOverride(zoneId, out var entry) && entry != null)
                    {
                        string? targetRel = assetType.ToLowerInvariant() switch
                        {
                            "terrain" => entry.Terrain,
                            "collision" => entry.Collision,
                            "skybox" => entry.Skybox,
                            _ => null
                        };

                        if (!string.IsNullOrEmpty(targetRel))
                        {
                            string key = VfsPathNormalizer.Normalize(targetRel);
                            if (pack.TryResolveAsset(key, out string physicalPath) ||
                                File.Exists(physicalPath = Path.Combine(pack.RootPath, targetRel)))
                            {
                                resolved = new ResolvedAsset(key, physicalPath, pack.Id, AssetCategory.Model, isOverride: true);
                                return true;
                            }
                        }
                    }
                }
            }

            return false;
        }

        private static AssetCategory ClassifyAsset(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext switch
            {
                ".dat" => AssetCategory.Dat,
                ".glb" or ".gltf" => AssetCategory.Model,
                ".dds" or ".png" or ".webp" or ".jpg" or ".jpeg" => AssetCategory.Texture,
                ".ogg" or ".flac" or ".wav" or ".mp3" => AssetCategory.Audio,
                ".json" or ".yaml" or ".yml" or ".xml" => AssetCategory.Data,
                _ => AssetCategory.Other
            };
        }

        public void ClearCache()
        {
            _datResolutionCache.Clear();
            _assetResolutionCache.Clear();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            lock (_lock) { StopConfigRetry(); }
            lock (_watcherLock)
            {
                _hotReloadWatcher?.Dispose();
                _hotReloadWatcher = null;
            }
            ClearCache();
        }
    }
}
