using Microsoft.Extensions.FileProviders;

namespace Kiji.Hosting;

internal static class ServedFiles
{
    internal static IEnumerable<string> Enumerate(IFileProvider files, string directory = "")
    {
        IFileInfo[] entries;
        try
        {
            entries = [.. files.GetDirectoryContents(directory)];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        return entries.SelectMany(entry =>
        {
            var path = directory.Length == 0 ? entry.Name : directory + "/" + entry.Name;
            return entry.IsDirectory ? Enumerate(files, path) : entry.Exists ? [path] : Array.Empty<string>();
        });
    }
}
