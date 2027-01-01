using System.Diagnostics;
using Xunit;

namespace Kiji.Tests;

internal static class TestLinks
{
    internal static async Task CreateDirectoryLinkAsync(string path, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(path, target);
            return;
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
    }
}
