using System.Diagnostics;
using Xunit;

namespace Kiji.Tests;

// On Windows, deleting a tree that holds a junction throws, so each test deletes its link first.
internal sealed class DirectoryLink : IDisposable
{
    private readonly string _path;

    private DirectoryLink(string path)
    {
        _path = path;
    }

    public void Dispose()
    {
        if (Directory.Exists(_path)) { Directory.Delete(_path); }
    }

    internal static async Task<DirectoryLink> CreateAsync(string path, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(path, target);
            return new DirectoryLink(path);
        }

        using var command = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            Arguments = $"/d /c mklink /J \"{path}\" \"{target}\"",
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        await command.StandardOutput.ReadToEndAsync();
        await command.WaitForExitAsync();
        Assert.Equal(0, command.ExitCode);
        return new DirectoryLink(path);
    }
}
