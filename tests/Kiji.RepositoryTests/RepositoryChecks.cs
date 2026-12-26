using System.Text.RegularExpressions;

namespace Kiji.RepositoryTests;

internal static partial class RepositoryChecks
{
    public static IReadOnlyList<(string Code, string Path)> Declared() =>
        [.. RepositoryFiles.List("*.targets").Concat(RepositoryFiles.List("*.csproj")).Concat(RepositoryFiles.List("tools/Kiji.Analyzers/*.cs"))
            .SelectMany(path => Declaration().Matches(RepositoryFiles.ReadText(path)).Select(match => (match.Groups[1].Value, path)))];

    [GeneratedRegex(@"(?:Code=""|id: "")(KR\d{4})""", RegexOptions.CultureInvariant)]
    private static partial Regex Declaration();
}
