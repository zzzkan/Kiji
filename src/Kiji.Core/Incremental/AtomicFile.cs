namespace Kiji.Incremental;

internal sealed class AtomicFile(string path) : IDisposable
{
    private bool _committed;

    internal string TemporaryPath { get; } = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid():N}.tmp");

    public void Dispose()
    {
        if (!_committed) { File.Delete(TemporaryPath); }
    }

    internal static void Write(string path, ReadOnlySpan<byte> bytes, bool overwrite = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = new AtomicFile(path);
        File.WriteAllBytes(file.TemporaryPath, bytes);
        file.Commit(overwrite);
    }

    internal static void Delete(FileSystemInfo entry)
    {
        if (OperatingSystem.IsWindows() && entry is FileInfo { IsReadOnly: true }) { WindowsFile.Delete(entry.FullName); }
        else { entry.Delete(); }
    }

    internal void Commit(bool overwrite = true)
    {
        try { File.Move(TemporaryPath, path, overwrite); }
        catch (UnauthorizedAccessException) when (overwrite && OperatingSystem.IsWindows())
        {
            WindowsFile.Replace(TemporaryPath, path);
        }
        _committed = true;
    }
}
