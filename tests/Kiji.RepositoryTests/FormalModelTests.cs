using System.Text.RegularExpressions;
using Xunit;

namespace Kiji.RepositoryTests;

public sealed partial class FormalModelTests
{
    [Fact]
    public void AllModelsWorkflowListsTheSourcePathsLinkedByEachReadme()
    {
        var workflows = RepositoryFiles.List(".github/workflows").ToDictionary(path => path, RepositoryFiles.ReadText, StringComparer.Ordinal);
        var models = RepositoryFiles.List("specs/*.tla").Select(path => path[..path.LastIndexOf('/')]).Distinct(StringComparer.Ordinal).ToList();
        Assert.NotEmpty(models);

        var failures = models.SelectMany(model => Failures(model, workflows)).Distinct(StringComparer.Ordinal).ToList();

        Assert.True(failures.Count == 0,
            "The workflow checking all models must list the source paths linked by their READMEs:"
            + Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void MappedSourcePathWithoutWorkflowFilterIsReported()
    {
        var workflow = ".github/workflows/specs.yml";
        var text = RepositoryFiles.ReadText(workflow).Replace("      - 'src/Kiji.Hosting/SiteEngine.cs'\n", string.Empty, StringComparison.Ordinal);

        var failures = Failures("specs/CachePublish", new Dictionary<string, string> { [workflow] = text }).ToList();

        Assert.Equal([$"{workflow}: add 'src/Kiji.Hosting/SiteEngine.cs' to the paths filter; specs/CachePublish/README.md maps the model to it."], failures);
    }

    [Fact]
    public void WorkflowSelectingOneModelFailsTheAllModelsCheck()
    {
        const string selected = """
            # run: java specs/Check.java
            - name: Run java specs/Check.java
              run: java specs/Check.java SharedImages
            """;
        var failures = Failures("specs/CachePublish", new Dictionary<string, string> { ["specs.yml"] = selected });

        Assert.Equal(["No workflow declares a run step for 'java specs/Check.java' without model arguments."], failures);
    }

    private static IEnumerable<string> Failures(string model, IReadOnlyDictionary<string, string> workflows)
    {
        var readme = $"{model}/README.md";
        if (!File.Exists(Path.Combine(RepositoryFiles.Root, readme)))
        {
            yield return $"{readme} is missing. Map each action to the C# operation it follows.";
            yield break;
        }

        var workflow = workflows.FirstOrDefault(entry => AllModelsStep().IsMatch(entry.Value));
        if (workflow.Key is null)
        {
            yield return "No workflow declares a run step for 'java specs/Check.java' without model arguments.";
            yield break;
        }

        var filters = PathFilter().Matches(workflow.Value).Select(match => match.Groups[1].Value).ToList();
        var sources = SourceLink().Matches(RepositoryFiles.ReadText(readme)).Select(match => match.Groups[1].Value)
            .Append($"{model}/README.md")
            .Distinct(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            if (!File.Exists(Path.Combine(RepositoryFiles.Root, source)))
            {
                yield return $"{readme}: {source} no longer exists. Update the mapping to the current implementation.";
            }
            else if (!filters.Any(filter => Matches(filter, source)))
            {
                yield return $"{workflow.Key}: add '{source}' to the paths filter; {readme} maps the model to it.";
            }
        }
    }

    private static bool Matches(string filter, string path) =>
        Regex.IsMatch(path, "^" + Regex.Escape(filter).Replace(@"\*\*", ".*", StringComparison.Ordinal).Replace(@"\*", "[^/]*", StringComparison.Ordinal) + "$");

    [GeneratedRegex("""^ *(?:- +)?run:[ \t]+(['"]?)java[ \t]+(?:\./)?specs/Check\.java\1(?:[ \t]+#.*)?[ \t]*$""", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex AllModelsStep();

    [GeneratedRegex(@"^\s+- '([^']+)'$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex PathFilter();

    [GeneratedRegex(@"\]\((?:\.\./)+(src/[^)#]+)", RegexOptions.CultureInvariant)]
    private static partial Regex SourceLink();
}
