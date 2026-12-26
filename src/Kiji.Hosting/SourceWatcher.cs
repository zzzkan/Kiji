namespace Kiji.Hosting;

internal sealed class SourceWatcher(IReadOnlyList<WatchedPath> inputs, DevServerStatusReporter reporter,
    Action<List<WatchedChange>> onChanged) : IAsyncDisposable
{
    private const int DebounceMilliseconds = 250;

    private readonly string _displayRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Directory.GetCurrentDirectory()));
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Dictionary<WatchedPath, (string Target, FileSystemWatcher Watcher)> _linkedWatchers = [];
    private readonly Lock _lock = new();
    private readonly List<WatchedChange> _pendingChanges = [];
    private Timer? _debounceTimer;
    private bool _disposed;

    internal void Start()
    {
        var remaining = inputs.Select(path => (Input: path, Root: path.WatchRoot))
            .OrderBy(static entry => entry.Root.Length).ToList();
        while (remaining.Count > 0)
        {
            var root = remaining[0].Root;
            var covered = remaining.Where(entry => WatchedPath.Contains(root, entry.Root))
                .Select(static entry => entry.Input).ToArray();
            remaining.RemoveAll(entry => WatchedPath.Contains(root, entry.Root));
            if (!Directory.Exists(root)) { continue; }
            _watchers.Add(StartWatcher(root, covered));
        }
        RefreshLinkedWatchers();
    }

    internal void RefreshLinkedWatchers()
    {
        foreach (var input in inputs.Where(input => input.Source == WatchedPathSource.Content))
        {
            try
            {
                RefreshLinkedWatcher(input);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                reporter.WatcherError(input.Source, input.Path, exception);
            }
        }
    }

    private void RefreshLinkedWatcher(WatchedPath input)
    {
        var directory = new DirectoryInfo(input.Path);
        var target = directory.LinkTarget is not null
            ? directory.ResolveLinkTarget(returnFinalTarget: true)?.FullName : null;
        if (_linkedWatchers.TryGetValue(input, out var existing))
        {
            if (existing.Target == target) { return; }
            existing.Watcher.Dispose();
            _linkedWatchers.Remove(input);
        }
        if (target is not null)
        {
            var physical = new WatchedPath(target);
            _linkedWatchers.Add(input, (target, StartWatcher(physical.WatchRoot, [physical])));
        }
    }

    private FileSystemWatcher StartWatcher(string root, WatchedPath[] covered)
    {
        var watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
        };

        void HandleChange(object sender, FileSystemEventArgs args)
        {
            var oldPath = (args as RenamedEventArgs)?.OldFullPath;
            WatchedPath? affected = null;
            foreach (var input in covered)
            {
                if (!input.Affects(args.FullPath, args.ChangeType)
                    && (oldPath is null || !input.Affects(oldPath, args.ChangeType))) { continue; }
                affected = input;
                if (input.Source is not WatchedPathSource.Static) { break; }
            }
            if (affected is null) { return; }

            if (args.ChangeType is WatcherChangeTypes.Changed && Directory.Exists(args.FullPath)) { return; }
            ScheduleReload(CreateWatchedChange(affected.Source, args.ChangeType, args.FullPath, oldPath));
        }

        watcher.Changed += HandleChange;
        watcher.Created += HandleChange;
        watcher.Deleted += HandleChange;
        watcher.Renamed += HandleChange;
        watcher.Error += (_, args) =>
        {
            var exception = args.GetException();
            foreach (var input in covered)
            {
                if (exception is not null) { reporter.WatcherError(input.Source, input.Path, exception); }
                ScheduleReload(CreateWatchedChange(input.Source, WatcherChangeTypes.Changed, input.Path));
            }
        };
        try
        {
            watcher.EnableRaisingEvents = true;
            return watcher;
        }
        catch { watcher.Dispose(); throw; }
    }

    public async ValueTask DisposeAsync()
    {
        lock (_lock) { _disposed = true; }
        if (_debounceTimer is not null) { await _debounceTimer.DisposeAsync(); }
        foreach (var watcher in _watchers) { watcher.Dispose(); }
        foreach (var (_, watcher) in _linkedWatchers.Values) { watcher.Dispose(); }
    }

    private void ScheduleReload(WatchedChange change)
    {
        lock (_lock)
        {
            if (_disposed) { return; }
            _pendingChanges.Add(change);
            _debounceTimer ??= new Timer(_ => OnDebounceElapsed(), state: null, Timeout.Infinite, Timeout.Infinite);
            _debounceTimer.Change(DebounceMilliseconds, Timeout.Infinite);
        }
    }

    private void OnDebounceElapsed()
    {
        List<WatchedChange> changes;
        lock (_lock)
        {
            changes = DeduplicateChanges(_pendingChanges);
            _pendingChanges.Clear();
        }
        if (changes.Count > 0) { onChanged(changes); }
    }

    internal static List<WatchedChange> DeduplicateChanges(IEnumerable<WatchedChange> changes)
    {
        var pathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return [.. changes
            .GroupBy(static change => change.FullPath, pathComparer)
            .Select(static group => group.Last() with
            {
                Source = group.Any(static change => change.Source is WatchedPathSource.Content)
                    ? WatchedPathSource.Content : WatchedPathSource.Static,
            })];
    }

    private WatchedChange CreateWatchedChange(
        WatchedPathSource source,
        WatcherChangeTypes changeType,
        string fullPath,
        string? oldFullPath = null)
    {
        fullPath = Path.GetFullPath(fullPath);
        return new WatchedChange(
            source,
            changeType,
            fullPath,
            GetDisplayPath(fullPath, _displayRoot),
            oldFullPath is null ? null : GetDisplayPath(Path.GetFullPath(oldFullPath), _displayRoot));
    }

    internal static string GetDisplayPath(string fullPath, string displayRoot)
    {
        fullPath = Path.GetFullPath(fullPath);
        displayRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(displayRoot));
        var relativePath = Path.GetRelativePath(displayRoot, fullPath);
        var parentPrefix = $"..{Path.DirectorySeparatorChar}";
        if (!Path.IsPathRooted(relativePath)
            && !string.Equals(relativePath, "..", StringComparison.Ordinal)
            && !relativePath.StartsWith(parentPrefix, StringComparison.Ordinal))
        {
            return string.Equals(relativePath, ".", StringComparison.Ordinal)
                ? relativePath
                : $".{Path.DirectorySeparatorChar}{relativePath}";
        }

        return fullPath;
    }
}
