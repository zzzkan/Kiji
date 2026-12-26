using System.IO.Enumeration;
using System.Runtime.ExceptionServices;
using Kiji.Incremental;
using YamlDotNet.Serialization;

namespace Kiji.Markdown;

internal sealed class MarkdownContentsBuilder<TFrontMatter>(
    string sourceId,
    string contentsDirectory,
    Func<MarkdownContent<TFrontMatter>, CancellationToken, Task<string>> renderAsync,
    Func<IDeserializer> createDeserializer,
    MarkdownSourceCache<TFrontMatter> sourceCache,
    ContentFileRegistry files,
    Func<FileInfo, bool>? filter)
{
    private static readonly StringComparison ExtensionComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        || OperatingSystem.IsIOS() || OperatingSystem.IsTvOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public IReadOnlyList<MarkdownContent<TFrontMatter>> Build()
    {
        if (!Directory.Exists(contentsDirectory))
        {
            throw new DirectoryNotFoundException($"Contents directory not found: {contentsDirectory}");
        }

        var markdownFiles = FindMarkdownFiles(new DirectoryInfo(contentsDirectory));

        var selected = filter is null ? markdownFiles : Array.FindAll(markdownFiles, file => filter(file));
        var items = new MarkdownContent<TFrontMatter>[selected.Length];
        using var deserializers = new ThreadLocal<IDeserializer>(createDeserializer);
        ForEachIndex(selected.Length, index =>
        {
            var file = selected[index];
            var source = sourceCache.GetOrRead(file, deserializers.Value!);
            var id = Path.GetRelativePath(contentsDirectory, file.FullName).Replace('\\', '/');
            items[index] = new MarkdownContent<TFrontMatter>(sourceId, id, file.FullName, source, renderAsync);
            files.Record(file, source.ContentHash);
        });

        var ids = new Dictionary<string, MarkdownContent<TFrontMatter>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (!ids.TryAdd(item.Id, item))
            {
                throw new InvalidOperationException(
                    $"Markdown files '{ids[item.Id].SourcePath}' and '{item.SourcePath}' share the content ID '{item.Id}'. "
                    + "IDs ignore case and use '/' separators; rename one of the files.");
            }
        }

        sourceCache.Prune(markdownFiles.Select(static file => file.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase));

        return items;
    }

    private static FileInfo[] FindMarkdownFiles(DirectoryInfo root)
    {
        var subdirectories = root.EnumerateDirectories().ToArray();
        var found = new FileInfo[subdirectories.Length + 1][];
        found[0] = [.. EnumerateMarkdownFiles(root.FullName, recurse: false)];
        ForEachIndex(subdirectories.Length, index =>
        {
            RejectLink(subdirectories[index]);
            found[index + 1] = [.. EnumerateMarkdownFiles(subdirectories[index].FullName, recurse: true)];
        });

        return [.. found.SelectMany(static group => group)
            .OrderBy(static file => file.FullName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static file => file.FullName, StringComparer.Ordinal)];
    }

    private static void ForEachIndex(int count, Action<int> body)
    {
        var errors = new Exception?[count];
        Parallel.For(0, count, index =>
        {
            try { body(index); }
            catch (Exception exception) { errors[index] = exception; }
        });

        if (Array.Find(errors, static error => error is not null) is { } first) { ExceptionDispatchInfo.Throw(first); }
    }

    private static FileSystemEnumerable<FileInfo> EnumerateMarkdownFiles(string directory, bool recurse)
    {
        return new FileSystemEnumerable<FileInfo>(
            directory,
            static (ref entry) => (FileInfo)entry.ToFileSystemInfo(),
            new EnumerationOptions
            {
                RecurseSubdirectories = recurse,
                AttributesToSkip = 0,
                IgnoreInaccessible = false,
            })
        {
            ShouldIncludePredicate = static (ref entry) =>
            {
                if (entry.IsDirectory || !entry.FileName.EndsWith(".md", ExtensionComparison))
                {
                    return false;
                }
                RejectLink(ref entry);
                return true;
            },
            ShouldRecursePredicate = static (ref entry) =>
            {
                RejectLink(ref entry);
                return true;
            },
        };
    }

    private static void RejectLink(ref FileSystemEntry entry)
    {
        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) { RejectLink(entry.ToFileSystemInfo()); }
    }

    private static void RejectLink(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 && entry.LinkTarget is not null)
        {
            throw new InvalidOperationException(
                $"Markdown content '{entry.FullName}' cannot be loaded through symbolic links or junctions below a content root.");
        }
    }
}
