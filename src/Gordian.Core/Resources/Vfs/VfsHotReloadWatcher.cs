// src/Gordian.Core/Resources/Vfs/VfsHotReloadWatcher.cs
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Gordian.Core.Diagnostics;

namespace Gordian.Core.Resources.Vfs
{
    /// <summary>
    /// Thread-safe, debounced filesystem watcher for runtime hot-reloading of VFS assets and mod packs.
    /// Safely suppresses intermediate write events and verifies file readability before notifying consumers.
    /// A folder created or moved in is read for the files already in it, which no event reports (the watch on a new folder
    /// is added only once its own event is seen, so on Linux a file that lands first is never reported), and a watcher that
    /// reports an error (its event queue overflowed, a folder's watch could not be added) raises a structural change, so
    /// the packs are re-mounted (#1263).
    /// </summary>
    public sealed class VfsHotReloadWatcher : IDisposable
    {
        private readonly object _lock = new();
        private readonly List<FileSystemWatcher> _watchers = new();
        private readonly ConcurrentDictionary<string, byte> _pendingChanges = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, byte> _newDirectories = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, int> _retries = new(StringComparer.OrdinalIgnoreCase);
        private const int MaxRetries = 40;
        private readonly Timer _debounceTimer;
        private readonly int _debounceDelayMs;
        private bool _disposed;

        /// <summary>
        /// Fired when an existing asset file is created, modified, or deleted.
        /// </summary>
        public event Action<IReadOnlyList<string>>? OnAssetsChanged;

        /// <summary>
        /// Fired when a directory addition/removal or manifest change occurs that requires pack re-indexing.
        /// </summary>
        public event Action? OnPacksStructureChanged;

        /// <summary>
        /// Fired once per settled burst of changes with every path that changed (created, written, renamed or deleted;
        /// files and folders), after <see cref="OnPacksStructureChanged"/> / <see cref="OnAssetsChanged"/>. The VFS
        /// re-indexes its packs on it (#374): a file added to or removed from a mounted pack changes the pack's index.
        /// </summary>
        public event Action<IReadOnlyList<string>>? OnChanged;

        public VfsHotReloadWatcher(int debounceDelayMs = 350)
        {
            _debounceDelayMs = debounceDelayMs;
            _debounceTimer = new Timer(OnDebounceElapsed, null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>
        /// Begins watching a directory and all subdirectories for changes.
        /// </summary>
        public void WatchDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                return;
            }

            lock (_lock)
            {
                try
                {
                    var watcher = new FileSystemWatcher(path)
                    {
                        IncludeSubdirectories = true,
                        NotifyFilter = NotifyFilters.FileName |
                                       NotifyFilters.DirectoryName |
                                       NotifyFilters.LastWrite |
                                       NotifyFilters.Size
                    };

                    watcher.Changed += OnFileSystemEvent;
                    watcher.Created += OnFileSystemEvent;
                    watcher.Deleted += OnFileSystemEvent;
                    watcher.Renamed += OnFileSystemRenamed;
                    watcher.Error += OnWatcherError;

                    watcher.EnableRaisingEvents = true;
                    _watchers.Add(watcher);

                    GordianLog.Info(LogCategories.Vfs, $"Hot-reload watching directory: {path}");
                }
                catch (Exception ex)
                {
                    GordianLog.Warn(LogCategories.Vfs, $"Could not attach hot-reload watcher to {path}: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Watches one file in a directory (not its subdirectories): <c>vfs.json</c>, whose pack toggles and priorities
        /// take effect when it is saved (#374).
        /// </summary>
        public void WatchFile(string directory, string fileName)
        {
            if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(fileName) || !Directory.Exists(directory))
            {
                return;
            }

            lock (_lock)
            {
                try
                {
                    var watcher = new FileSystemWatcher(directory, fileName)
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                    };

                    watcher.Changed += OnFileSystemEvent;
                    watcher.Created += OnFileSystemEvent;
                    watcher.Deleted += OnFileSystemEvent;
                    watcher.Renamed += OnFileSystemRenamed;
                    watcher.Error += OnWatcherError;

                    watcher.EnableRaisingEvents = true;
                    _watchers.Add(watcher);

                    GordianLog.Info(LogCategories.Vfs, $"Hot-reload watching file: {Path.Combine(directory, fileName)}");
                }
                catch (Exception ex)
                {
                    GordianLog.Warn(LogCategories.Vfs, $"Could not attach hot-reload watcher to {Path.Combine(directory, fileName)}: {ex.Message}");
                }
            }
        }

        private void OnFileSystemEvent(object sender, FileSystemEventArgs e)
        {
            if (e.ChangeType == WatcherChangeTypes.Created) NoteIfDirectory(e.FullPath);
            EnqueueChange(e.FullPath);
        }

        private void OnFileSystemRenamed(object sender, RenamedEventArgs e)
        {
            NoteIfDirectory(e.FullPath);
            EnqueueChange(e.OldFullPath);
            EnqueueChange(e.FullPath);
        }

        /// <summary>
        /// A folder created or moved in: its files are read when the burst settles (<see cref="AddFilesOfNewDirectories"/>),
        /// as the events for the files that were in it before its watch existed never come.
        /// </summary>
        private void NoteIfDirectory(string path)
        {
            if (!_disposed && Directory.Exists(path)) _newDirectories[path] = 0;
        }

        /// <summary>
        /// A watcher's error: its event queue overflowed, or the watch on a new folder could not be added. Changes may have
        /// been missed, so what it watches goes in as a change: its folder, which makes the next burst a structural one and
        /// the VFS re-mounts every pack, or its one file (<c>vfs.json</c>), which re-mounts them unless the file is still the
        /// VFS's own save (#1263).
        /// </summary>
        internal void OnWatcherError(object sender, ErrorEventArgs e)
        {
            if (sender is not FileSystemWatcher watcher) return;
            string path = watcher.IncludeSubdirectories ? watcher.Path : Path.Combine(watcher.Path, watcher.Filter);
            GordianLog.Warn(LogCategories.Vfs, $"Hot-reload watcher on '{path}' reported an error ({e.GetException().Message}): re-mounting the packs.");
            EnqueueChange(path);
        }

        private void EnqueueChange(string path)
        {
            if (_disposed || string.IsNullOrWhiteSpace(path)) return;

            if (IsIgnored(path)) return;

            _pendingChanges[path] = 0;

            // Reset debounce timer
            try
            {
                _debounceTimer.Change(_debounceDelayMs, Timeout.Infinite);
            }
            catch (ObjectDisposedException) { }
        }

        /// <summary>Hidden files and <c>desktop.ini</c>, which are never assets.</summary>
        private static bool IsIgnored(string path)
        {
            string fileName = Path.GetFileName(path);
            return fileName.StartsWith('.') || fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);
        }

        private void OnDebounceElapsed(object? state)
        {
            if (_disposed) return;

            // Taken out one by one, so a change that comes in meanwhile stays for the next burst rather than being cleared
            // unseen (its own event re-armed the timer).
            var changedPaths = new List<string>();
            foreach (var path in _pendingChanges.Keys)
            {
                if (_pendingChanges.TryRemove(path, out _)) changedPaths.Add(path);
            }
            AddFilesOfNewDirectories(changedPaths);

            if (changedPaths.Count == 0) return;

            bool structuralChange = false;
            var accessibleChangedFiles = new List<string>();

            foreach (var path in changedPaths)
            {
                if (Directory.Exists(path) || Path.GetFileName(path).Equals("manifest.json", StringComparison.OrdinalIgnoreCase) ||
                    Path.GetFileName(path).Equals("vfs.json", StringComparison.OrdinalIgnoreCase))
                {
                    structuralChange = true;
                }

                if (File.Exists(path))
                {
                    if (WaitForFileReady(path))
                    {
                        _retries.TryRemove(path, out _);
                        accessibleChangedFiles.Add(path);
                    }
                    else if (_retries.AddOrUpdate(path, 1, (_, n) => n + 1) <= MaxRetries)
                    {
                        // Still being written (a large pack being copied in): look again after the next quiet period,
                        // so the last file of a copy is not missed when no further event comes for it.
                        EnqueueChange(path);
                    }
                    else
                    {
                        _retries.TryRemove(path, out _);
                        GordianLog.Warn(LogCategories.Vfs, $"Hot-reload gave up waiting for '{path}' to be readable.");
                    }
                }
                else
                {
                    // File was deleted
                    accessibleChangedFiles.Add(path);
                }
            }

            if (structuralChange)
            {
                GordianLog.Info(LogCategories.Vfs, "Hot-reload detected structural pack changes. Triggering re-index.");
                OnPacksStructureChanged?.Invoke();
            }

            if (accessibleChangedFiles.Count > 0)
            {
                GordianLog.Info(LogCategories.Vfs, $"Hot-reload detected {accessibleChangedFiles.Count} asset changes.");
                OnAssetsChanged?.Invoke(accessibleChangedFiles);
            }

            if (structuralChange || accessibleChangedFiles.Count > 0)
            {
                OnChanged?.Invoke(changedPaths);
            }
        }

        /// <summary>
        /// Adds to <paramref name="changedPaths"/> the files in every folder created or moved in since the last burst (and in
        /// its subfolders), so they are waited for until readable and reported like files that raised their own event.
        /// </summary>
        private void AddFilesOfNewDirectories(List<string> changedPaths)
        {
            if (_newDirectories.IsEmpty) return;
            var seen = new HashSet<string>(changedPaths, StringComparer.OrdinalIgnoreCase);
            foreach (var directory in _newDirectories.Keys)
            {
                if (!_newDirectories.TryRemove(directory, out _)) continue;
                try
                {
                    foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                    {
                        if (!IsIgnored(file) && seen.Add(file)) changedPaths.Add(file);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Gone or moved again before it was read: its own events cover it.
                }
            }
        }

        private static bool WaitForFileReady(string filePath)
        {
            // Give file writes up to 500ms to release locks
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    using var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    return true;
                }
                catch (IOException)
                {
                    Thread.Sleep(100);
                }
                catch (Exception)
                {
                    return false;
                }
            }

            return false;
        }

        public void Stop()
        {
            lock (_lock)
            {
                foreach (var watcher in _watchers)
                {
                    try
                    {
                        watcher.EnableRaisingEvents = false;
                        watcher.Dispose();
                    }
                    catch { }
                }
                _watchers.Clear();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            Stop();
            _debounceTimer.Dispose();
        }
    }
}
