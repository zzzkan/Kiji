using System.Diagnostics;

namespace Kiji.RepositoryTests;

internal static class RepositoryFiles
{
    public static string Root { get; } = FindRoot();

    public static IReadOnlyList<string> List(string pathspec)
    {
        var links = SymbolicLinks();
        return [.. Git("ls-files", "-z", "--cached", "--others", "--exclude-standard", "--", pathspec)
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(path => !links.ContainsKey(path) && File.Exists(Path.Combine(Root, path)))
            .Order(StringComparer.Ordinal)];
    }

    public static IReadOnlyDictionary<string, string> SymbolicLinks() =>
        Git("ls-files", "-z", "--stage")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('\t', 2))
            .Where(entry => entry[0].StartsWith("120000 ", StringComparison.Ordinal))
            .ToDictionary(entry => entry[1], entry => Git("cat-file", "blob", entry[0].Split(' ')[1]), StringComparer.Ordinal);

    public static string ReadText(string path) =>
        File.ReadAllText(Path.Combine(Root, path)).ReplaceLineEndings("\n");

    private static string Git(params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var git = Process.Start(start) ?? throw new InvalidOperationException("git did not start.");
        var standardError = git.StandardError.ReadToEndAsync();
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        if (git.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {arguments[0]} failed: {standardError.Result}");
        }

        return output;
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Kiji.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Kiji.slnx was not found above the test output directory.");
    }
}
