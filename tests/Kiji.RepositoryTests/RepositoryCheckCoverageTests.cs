using Xunit;

namespace Kiji.RepositoryTests;

public sealed class RepositoryCheckCoverageTests
{
    [Fact]
    public void EveryRepositoryCheckHasATestThatTriggersIt()
    {
        var checks = RepositoryChecks.Declared();
        var tests = RepositoryFiles.List("tests/Kiji.Analyzers.Tests/*.cs").Concat(RepositoryFiles.List("tests/Kiji.RepositoryTests/*.cs"))
            .Where(path => !path.EndsWith($"/{nameof(RepositoryCheckCoverageTests)}.cs", StringComparison.Ordinal))
            .Select(RepositoryFiles.ReadText)
            .ToList();

        Assert.NotEmpty(checks);
        var untested = checks.Where(check => !tests.Any(test => test.Contains($"\"{check.Code}\"", StringComparison.Ordinal)))
            .Select(check => $"{check.Code} ({check.Path}) has no test that asserts it. Add one in Kiji.Analyzers.Tests or Kiji.RepositoryTests that makes the check fail.")
            .Distinct()
            .ToList();

        Assert.True(untested.Count == 0, string.Join(Environment.NewLine, untested));
    }
}
