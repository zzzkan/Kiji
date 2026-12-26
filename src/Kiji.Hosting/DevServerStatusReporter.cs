using Microsoft.Extensions.Configuration;

namespace Kiji.Hosting;

internal sealed class DevServerStatusReporter
{
    private const int DotNetWatchPrefixWidth = 12;
    private const string Yellow = "\u001b[33m";
    private const string EmphasizedUrl = "\u001b[1;4:4;36m";
    private const string Reset = "\u001b[0m";
    private const string DarkGray = "\u001b[90m";
    private static readonly string AlignedPrefix = "kiji".PadRight(DotNetWatchPrefixWidth);

    private readonly TextWriter _output;
    private readonly bool _useEmoji;
    private readonly bool _useAnsiColor;
    private readonly Lock _writeLock = new();

    internal DevServerStatusReporter(TextWriter output, bool useEmoji, bool useAnsiColor = false)
    {
        _output = output;
        _useEmoji = useEmoji;
        _useAnsiColor = useAnsiColor;
    }

    internal static DevServerStatusReporter Create(
        IConfiguration configuration, TextWriter output, bool isOutputRedirected)
    {
        var useEmoji = !IsTruthy(configuration["DOTNET_WATCH_SUPPRESS_EMOJIS"]);
        var useAnsiColor = !isOutputRedirected &&
            !IsTruthy(configuration["NO_COLOR"]) &&
            !string.Equals(configuration["TERM"], "dumb", StringComparison.OrdinalIgnoreCase);

        return new DevServerStatusReporter(output, useEmoji, useAnsiColor);
    }

    internal void DevServerStarted(
        Uri address,
        IReadOnlyList<string> contentPaths,
        bool watchesStaticAssets)
    {
        var displayAddress = _useAnsiColor ? $"{EmphasizedUrl}{address}{Reset}" : address.ToString();
        WriteLine(StatusKind.Started, $"Dev server started at {displayAddress}");
        foreach (var contentPath in contentPaths)
        {
            WriteLine(StatusKind.Change, $"Watching content: '{contentPath}'.");
        }

        if (watchesStaticAssets)
        {
            WriteLine(StatusKind.Change, "Watching static assets.");
        }
    }

    internal void ChangesDetected(IReadOnlyList<WatchedChange> changes, int reloadedClientCount)
    {
        foreach (var change in changes)
        {
            WriteLine(StatusKind.Change, change.ToStatusMessage());
        }

        WriteLine(
            reloadedClientCount > 0 ? StatusKind.Reload : StatusKind.Skip,
            reloadedClientCount > 0
                ? $"Reloaded {reloadedClientCount} browser client(s)."
                : "Browser reload skipped: no clients connected; changes will be visible on the next request.");
    }

    internal void CodeUpdated(int reloadedClientCount)
    {
        WriteLine(
            reloadedClientCount > 0 ? StatusKind.Reload : StatusKind.Skip,
            reloadedClientCount > 0
                ? $"Page cache refreshed after a code update; reloaded {reloadedClientCount} browser client(s)."
                : "Page cache refreshed after a code update; browser reload skipped: no clients connected.");
    }

    internal void WatcherError(WatchedPathSource source, string path, Exception exception)
    {
        var sourceName = source switch
        {
            WatchedPathSource.Content => "content",
            WatchedPathSource.Static => "static",
            _ => throw new InvalidOperationException($"Unknown watched path source '{source}'."),
        };
        WriteLine(
            StatusKind.Warning,
            $"File watcher for {sourceName} path '{path}' failed: {exception.Message}");
    }

    private static bool IsTruthy(string? value)
    {
        return string.Equals(value, "1", StringComparison.Ordinal)
            || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
    }

    private void WriteLine(StatusKind kind, string message)
    {
        lock (_writeLock)
        {
            if (_useAnsiColor)
            {
                var body = kind is StatusKind.Warning ? $"{Yellow}{message}{Reset}" : message;
                _output.WriteLine($"{DarkGray}{AlignedPrefix} {GetMarker(kind)}{Reset} {body}");
            }
            else
            {
                _output.WriteLine($"{AlignedPrefix} {GetMarker(kind)} {message}");
            }

            _output.Flush();
        }
    }

    private string GetMarker(StatusKind kind)
    {
        if (_useEmoji)
        {
            return kind switch
            {
                StatusKind.Started => "🚀",
                StatusKind.Change => "⌚",
                StatusKind.Reload => "🔥",
                StatusKind.Skip => "↪",
                StatusKind.Warning => "⚠",
                _ => throw new InvalidOperationException($"Unknown status kind '{kind}'."),
            };
        }

        return kind switch
        {
            StatusKind.Started => "[Started]",
            StatusKind.Change => "[Watch]",
            StatusKind.Reload => "[Reload]",
            StatusKind.Skip => "[Skip]",
            StatusKind.Warning => "[Warn]",
            _ => throw new InvalidOperationException($"Unknown status kind '{kind}'."),
        };
    }

    private enum StatusKind
    {
        Started,
        Change,
        Reload,
        Skip,
        Warning,
    }
}
