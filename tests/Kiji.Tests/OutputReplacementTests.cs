using System.Diagnostics;
using Kiji.Sitemaps;
using SkiaSharp;
using Xunit;

namespace Kiji.Tests;

public sealed class OutputReplacementTests : IncrementalTestSite
{
    private static async Task PublishAsync(string root)
    {
        var builder = CreateBuilder(root);
        builder.AddSitemap();
        builder.AddArtifact("version.txt", static (output, _, token) => output.WriteAsync("1"u8.ToArray(), token).AsTask());
        await using var app = builder.BuildSite();
        await app.PublishAsync(Path.Combine(root, "dist"));
    }

    private static async Task HardLinkAsync(string link, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        var command = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe") { Arguments = $"/d /c mklink /H \"{link}\" \"{file}\"" }
            : new ProcessStartInfo("ln", [file, link]);
        command.RedirectStandardOutput = true;
        using var process = Process.Start(command)!;
        await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
    }

    private static string[] RelativeFiles(string directory) =>
        [.. Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(directory, file)).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Republish_ReplacesEveryOutputAndLeavesItsHardLinkedBackupAlone(bool readOnly)
    {
        var root = CreateSiteRoot("backup");
        var dist = Path.Combine(root, "dist");
        var backup = Path.Combine(root, "backup");
        TestImages.WritePng(Path.Combine(root, "content", "photo.png"), 32, 32, SKColors.Red);
        await WritePostAsync(root, "photo", "Photo", "![Photo](photo.png)");
        await PublishAsync(root);
        var published = RelativeFiles(dist);
        var retired = Path.Combine(root, "static", "retired.css");
        await File.WriteAllTextAsync(retired, "retired");
        await PublishAsync(root);
        var files = RelativeFiles(dist);
        foreach (var file in files)
        {
            var output = Path.Combine(dist, file);
            await File.WriteAllTextAsync(output, "old");
            await HardLinkAsync(Path.Combine(backup, file), output);
            if (readOnly) { File.SetAttributes(output, FileAttributes.ReadOnly); }
        }
        File.Delete(retired);
        await WritePostAsync(root, "changing", "Changing Post", "Edited body.");

        await PublishAsync(root);

        Assert.Equal(published, RelativeFiles(dist));
        Assert.Contains("Edited body.", await File.ReadAllTextAsync(Path.Combine(dist, "md", "changing", "index.html")), StringComparison.Ordinal);
        Assert.All(published, file => Assert.NotEqual("old", File.ReadAllText(Path.Combine(dist, file))));
        Assert.Equal(files, RelativeFiles(backup));
        Assert.All(files, file =>
        {
            var copy = new FileInfo(Path.Combine(backup, file));
            Assert.Equal("old", File.ReadAllText(copy.FullName));
            Assert.Equal(readOnly, copy.IsReadOnly);
            copy.IsReadOnly = false;
        });
    }

    [Fact]
    public async Task ReadOnlyStaticFile_IsPublishedWritableAndReplacedWhenItChanges()
    {
        var root = CreateSiteRoot("read-only-source");
        var source = new FileInfo(Path.Combine(root, "static", "app.css"));
        var output = new FileInfo(Path.Combine(root, "dist", "app.css"));
        foreach (var content in new[] { "one", "two" })
        {
            source.IsReadOnly = false;
            await File.WriteAllTextAsync(source.FullName, content);
            source.IsReadOnly = true;

            await PublishAsync(root);

            output.Refresh();
            Assert.Equal(content, await File.ReadAllTextAsync(output.FullName));
            Assert.False(output.IsReadOnly);
        }
        source.IsReadOnly = false;
    }

    [Fact]
    public async Task ReadOnlyOutputLink_IsRemovedWithoutTouchingWhatItPointsTo()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() && !Environment.IsPrivilegedProcess, "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("read-only-link");
        await PublishAsync(root);
        var target = new FileInfo(Path.Combine(root, "outside.txt"));
        await File.WriteAllTextAsync(target.FullName, "keep");
        target.IsReadOnly = true;
        var link = Path.Combine(root, "dist", "stray.txt");
        File.CreateSymbolicLink(link, target.FullName);
        File.SetAttributes(link, FileAttributes.ReadOnly);

        await PublishAsync(root);

        Assert.DoesNotContain(link, Directory.GetFiles(Path.Combine(root, "dist")));
        Assert.Equal("keep", await File.ReadAllTextAsync(target.FullName));
        target.Refresh();
        Assert.True(target.IsReadOnly);
        target.IsReadOnly = false;
    }

    [Fact]
    public async Task FailedReplacement_KeepsTheOldOutputAndItsBackupAndLeavesNoTemporaryFile()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess, "Root can write to a read-only directory.");
        var root = CreateSiteRoot("failed-replacement");
        await PublishAsync(root);
        var page = Path.Combine(root, "dist", "md", "changing", "index.html");
        var directory = Path.GetDirectoryName(page)!;
        var backup = Path.Combine(root, "backup.html");
        await HardLinkAsync(backup, page);
        var old = await File.ReadAllTextAsync(page);
        await WritePostAsync(root, "changing", "Changing Post", "Edited body.");

        await using (var reader = new FileStream(page, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (!OperatingSystem.IsWindows()) { File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserExecute); }
            var error = await Record.ExceptionAsync(() => PublishAsync(root));
            if (!OperatingSystem.IsWindows()) { File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
            Assert.NotNull(error);
            Assert.True(error is IOException or UnauthorizedAccessException, error.ToString());
            Assert.Contains(directory, error.Message, StringComparison.Ordinal);
        }

        Assert.Equal([page], Directory.GetFiles(directory));
        Assert.Equal(old, await File.ReadAllTextAsync(page));
        Assert.Equal(old, await File.ReadAllTextAsync(backup));

        await PublishAsync(root);
        Assert.Contains("Edited body.", await File.ReadAllTextAsync(page), StringComparison.Ordinal);
        Assert.Equal(old, await File.ReadAllTextAsync(backup));
    }
}
