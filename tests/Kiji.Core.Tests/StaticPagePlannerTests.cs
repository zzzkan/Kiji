using CsCheck;
using Kiji.Paths;
using Kiji.Rendering;
using Kiji.Routing;
using Xunit;

namespace Kiji.Core.Tests;

public sealed class StaticPagePlannerTests
{
    [Theory]
    [InlineData("/blog/{slug:alpha}/", "route constraints")]
    [InlineData("/blog/{slug?}/", "optional parameters")]
    [InlineData("/blog/{*slug}/", "catch-all parameters")]
    [InlineData("/blog/archive-{slug}/", "composite segment")]
    public void UnsupportedRouteSyntax_FailsWithTemplateAndReason(string template, string reason)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => StaticPageDefinition.Create(template));
        Assert.Contains(template, exception.Message, StringComparison.Ordinal);
        Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PlanPages_RejectsPagesThatWouldShareAFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "kiji-output");
        var segment = Gen.OneOfConst("posts", "Posts", "a", "index.html", ".", "..", "{Slug}", "{Tag}");
        var value = Gen.OneOfConst("a", "A", "b", "posts", "index.html", ". ", "x y", "%2F");
        var page = Gen.Select(segment.Array[0, 3], value.Array[2].Array[0, 3]);

        page.Array[0, 4].Sample(
            generated =>
            {
                var discovered = new List<PageDiscovery.DiscoveredPage>();
                var parameters = new Dictionary<string, List<IReadOnlyDictionary<string, object?>>>(StringComparer.OrdinalIgnoreCase);
                foreach (var (segments, matches) in generated)
                {
                    if (segments.Count(static s => s.StartsWith('{')) != segments.Where(static s => s.StartsWith('{')).Distinct().Count())
                    {
                        continue;
                    }

                    StaticPageDefinition definition;
                    try
                    {
                        definition = StaticPageDefinition.Create("/" + string.Join('/', segments));
                    }
                    catch (InvalidOperationException)
                    {
                        continue;
                    }

                    if (discovered.Any(existing => string.Equals(existing.SourceIdentifier, definition.SourceIdentifier, StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    discovered.Add(new PageDiscovery.DiscoveredPage(definition.SourceIdentifier, typeof(object), definition));
                    if (definition.IsDynamic)
                    {
                        parameters[definition.SourceIdentifier] = [.. matches.Select(match =>
                            (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
                            {
                                ["Slug"] = match[0],
                                ["Tag"] = match[1],
                            })];
                    }
                }

                IReadOnlyList<PageRenderRequest> planned;
                try
                {
                    planned = StaticPagePlanner.PlanPages(discovered, parameters);
                }
                catch (InvalidOperationException)
                {
                    return;
                }

                var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var request in planned)
                {
                    string file;
                    try
                    {
                        file = PathContainment.ResolveUnderRoot(root, request.OutputRelativePath, "Page output path");
                    }
                    catch (InvalidOperationException)
                    {
                        return;
                    }

                    Assert.True(files.Add(file), $"Two pages write {file}.");
                }

                foreach (var file in files)
                {
                    Assert.False(files.Contains(Path.GetDirectoryName(file)!), $"{Path.GetDirectoryName(file)} is both a page file and a directory.");
                }
            },
            iter: 10_000,
            print: static generated => string.Join("; ", generated.Select(static page =>
                "/" + string.Join('/', page.Item1) + " with " + string.Join(", ", page.Item2.Select(static match => $"({match[0]}, {match[1]})")))));
    }
}
