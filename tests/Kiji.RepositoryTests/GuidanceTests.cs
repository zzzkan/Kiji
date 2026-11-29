using System.Text.RegularExpressions;
using Xunit;

namespace Kiji.RepositoryTests;

public sealed partial class GuidanceTests
{
    private const string SkillsLink = ".claude/skills";
    private const string SkillsLinkTarget = "../.agents/skills";
    private const int UntestedBaseline = 4;

    [Fact]
    public void ReferencedPathsExist()
    {
        var failures = new List<string>();
        foreach (var file in GuidanceFiles())
        {
            var text = RepositoryFiles.ReadText(file);
            foreach (var path in RepositoryPath().Matches(text).Select(match => match.Value).Distinct(StringComparer.Ordinal))
            {
                if (!Exists(path))
                {
                    failures.Add($"{file}: {path}");
                }
            }

            var skill = SkillDirectory(file);
            foreach (var path in SkillPath().Matches(text).Select(match => match.Value).Distinct(StringComparer.Ordinal))
            {
                if (skill is null ? !Exists(path) : !Exists($"{skill}/{path}"))
                {
                    failures.Add($"{file}: {path}");
                }
            }
        }

        Assert.True(failures.Count == 0,
            "Guidance names paths that do not exist. Point each at the file or directory that replaced it, or remove the sentence:"
            + Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void ReferencedTestsAndChecksExist()
    {
        var types = TypeSources();
        var checks = DeclaredChecks();
        var failures = new List<string>();
        foreach (var file in GuidanceFiles())
        {
            var text = RepositoryFiles.ReadText(file);
            foreach (var match in TypeReference().Matches(text).DistinctBy(match => match.Value))
            {
                var type = match.Groups["type"].Value;
                if (!types.TryGetValue(type, out var source))
                {
                    failures.Add($"{file}: {type} is not a class in tests/ or benchmarks/");
                }
                else if (match.Groups["member"].Success && !Regex.IsMatch(source, $@"\b{Regex.Escape(match.Groups["member"].Value)}\s*\("))
                {
                    failures.Add($"{file}: {match.Value} is not a method of {type}");
                }
            }

            foreach (var code in CheckCode().Matches(text).Select(match => match.Value).Distinct(StringComparer.Ordinal))
            {
                if (!checks.Contains(code))
                {
                    failures.Add($"{file}: {code} is not declared by an analyzer or MSBuild check");
                }
            }
        }

        Assert.True(failures.Count == 0,
            "Guidance names tests or checks that do not exist. Name the test or check that enforces the rule now, or remove the sentence:"
            + Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void SkillsDeclareTheirNameAndWhenToUseThem()
    {
        var failures = new List<string>();
        foreach (var directory in Directory.GetDirectories(Path.Combine(RepositoryFiles.Root, ".agents", "skills")).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(directory);
            var path = $".agents/skills/{name}/SKILL.md";
            if (!File.Exists(Path.Combine(RepositoryFiles.Root, path)))
            {
                failures.Add($"{path} is missing.");
                continue;
            }

            var frontMatter = FrontMatter().Match(RepositoryFiles.ReadText(path));
            if (!frontMatter.Success)
            {
                failures.Add($"{path} does not start with --- front matter.");
                continue;
            }

            if (!Regex.IsMatch(frontMatter.Groups[1].Value, $@"^name: {Regex.Escape(name)}$", RegexOptions.Multiline))
            {
                failures.Add($"{path}: name must be {name}, the directory name.");
            }

            if (!Regex.IsMatch(frontMatter.Groups[1].Value, @"^description: \S", RegexOptions.Multiline))
            {
                failures.Add($"{path}: description must say what the skill does and when to use it.");
            }
        }

        Assert.True(failures.Count == 0,
            "Agents find a skill only through its front matter:" + Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void ClaudeCodeSeesTheSkills()
    {
        var link = new FileInfo(Path.Combine(RepositoryFiles.Root, SkillsLink));
        var target = link.LinkTarget ?? RepositoryFiles.SymbolicLinks().GetValueOrDefault(SkillsLink);

        Assert.True(target?.Replace('\\', '/') == SkillsLinkTarget,
            $"Claude Code reads skills only from {SkillsLink}. Make it a symbolic link to {SkillsLinkTarget}: ln -s {SkillsLinkTarget} {SkillsLink}");
    }

    [Fact]
    public void ContractStatementsNameWhatEnforcesThem()
    {
        var types = TypeSources();
        var failures = new List<string>();
        var untested = 0;
        foreach (var file in RepositoryFiles.List(".agents/contracts").Where(path => path.EndsWith(".md", StringComparison.Ordinal)))
        {
            foreach (var statement in Statements(RepositoryFiles.ReadText(file)))
            {
                var tag = StatementTag().Match(statement);
                if (!tag.Success)
                {
                    failures.Add($"{file}: \"{statement}\" ends with neither (enforced by: ...), [judgment] nor [untested].");
                    continue;
                }

                if (tag.Groups["untested"].Success)
                {
                    untested++;
                }

                if (!tag.Groups["enforcers"].Success)
                {
                    continue;
                }

                foreach (var enforcer in tag.Groups["enforcers"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var member = TestMember().Match(enforcer);
                    var exists = enforcer.Contains('/', StringComparison.Ordinal)
                        ? Exists(enforcer)
                        : member.Success && types.TryGetValue(member.Groups[1].Value, out var source)
                            && Regex.IsMatch(source, $@"\b{Regex.Escape(member.Groups[2].Value)}\s*\(");
                    if (!exists)
                    {
                        failures.Add($"{file}: {enforcer} is neither a repository path nor a Class.Method under tests/ or benchmarks/.");
                    }
                }
            }
        }

        Assert.True(failures.Count == 0,
            "Each contract statement names the tests or scripts that fail when it breaks, or says why none can:"
            + Environment.NewLine + string.Join(Environment.NewLine, failures));
        Assert.True(untested <= UntestedBaseline,
            $"Contracts have {untested} [untested] statements, more than the {UntestedBaseline} allowed. Add a test that fails when the new statement breaks.");
        Assert.True(untested == UntestedBaseline,
            $"Contracts have {untested} [untested] statements. Lower {nameof(GuidanceTests)}.{nameof(UntestedBaseline)} to {untested} so it cannot grow back.");
    }

    private static IEnumerable<string> Statements(string text)
    {
        var current = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            if (current.Count > 0 && line.StartsWith("  ", StringComparison.Ordinal))
            {
                current.Add(line.Trim());
                continue;
            }

            if (current.Count > 0)
            {
                yield return string.Join(' ', current);
                current.Clear();
            }

            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                current.Add(line[2..].Trim());
            }
        }

        if (current.Count > 0)
        {
            yield return string.Join(' ', current);
        }
    }

    private static IEnumerable<string> GuidanceFiles() =>
        RepositoryFiles.List(".agents").Where(path => path.EndsWith(".md", StringComparison.Ordinal))
            .Append("AGENTS.md")
            .Append(".github/PULL_REQUEST_TEMPLATE.md");

    private static string? SkillDirectory(string file)
    {
        var parts = file.Split('/');
        return parts.Length > 3 && parts[0] == ".agents" && parts[1] == "skills" ? $".agents/skills/{parts[2]}" : null;
    }

    private static bool Exists(string path)
    {
        var full = Path.Combine(RepositoryFiles.Root, path);
        return File.Exists(full) || Directory.Exists(full);
    }

    private static Dictionary<string, string> TypeSources()
    {
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in RepositoryFiles.List("tests/*.cs").Concat(RepositoryFiles.List("benchmarks/*.cs")))
        {
            var text = RepositoryFiles.ReadText(path);
            foreach (Match match in ClassDeclaration().Matches(text))
            {
                sources[match.Groups[1].Value] = sources.GetValueOrDefault(match.Groups[1].Value) + text;
            }
        }

        return sources;
    }

    private static HashSet<string> DeclaredChecks() =>
        [.. RepositoryFiles.List("*.targets").Concat(RepositoryFiles.List("*.csproj")).Concat(RepositoryFiles.List("tools/Kiji.Analyzers/*.cs"))
            .SelectMany(path => CheckDeclaration().Matches(RepositoryFiles.ReadText(path)).Select(match => match.Groups[1].Value))];

    [GeneratedRegex(@"(?<![\w./-])(?:src|tests|docs|benchmarks|tools|\.agents|\.github|\.claude)/[\w./-]*\w", RegexOptions.CultureInvariant)]
    private static partial Regex RepositoryPath();

    [GeneratedRegex(@"(?<![\w./-])scripts/[\w./-]*\w", RegexOptions.CultureInvariant)]
    private static partial Regex SkillPath();

    [GeneratedRegex(@"(?<![\w.])(?<type>[A-Z]\w*(?:Tests|Benchmarks))\b(?:\.(?<member>[A-Z]\w*))?", RegexOptions.CultureInvariant)]
    private static partial Regex TypeReference();

    [GeneratedRegex(@"\bKR\d{4}\b", RegexOptions.CultureInvariant)]
    private static partial Regex CheckCode();

    [GeneratedRegex(@"\bclass\s+([A-Z]\w*)", RegexOptions.CultureInvariant)]
    private static partial Regex ClassDeclaration();

    [GeneratedRegex(@"(?:Code=""|id: "")(KR\d{4})""", RegexOptions.CultureInvariant)]
    private static partial Regex CheckDeclaration();

    [GeneratedRegex(@"(?:\(enforced by: (?<enforcers>[^()]+)\)|\[judgment\]|(?<untested>\[untested\]))\z", RegexOptions.CultureInvariant)]
    private static partial Regex StatementTag();

    [GeneratedRegex(@"\A([A-Z]\w*)\.([A-Z]\w*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex TestMember();

    [GeneratedRegex(@"\A---\n(.*?)\n---\n", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex FrontMatter();
}
