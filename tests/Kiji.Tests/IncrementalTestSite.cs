using Kiji.Markdown;
using Kiji.Tests.TestSite;
using Microsoft.Extensions.DependencyInjection;

namespace Kiji.Tests;

public abstract class IncrementalTestSite : IDisposable
{
    private protected readonly string _testDir = Directory.CreateTempSubdirectory("kiji-incremental-build-").FullName;

    public void Dispose()
    {
        Directory.Delete(_testDir, recursive: true);
        GC.SuppressFinalize(this);
    }

    private protected string CreateSiteRoot(string name)
    {
        var root = Path.Combine(_testDir, name);
        Directory.CreateDirectory(Path.Combine(root, "content"));
        Directory.CreateDirectory(Path.Combine(root, "static"));

        File.WriteAllText(Path.Combine(root, "static", "app.css"), "body { margin: 0; }");
        WritePostAsync(root, "stable", "Stable Post", "Stable body.").GetAwaiter().GetResult();
        WritePostAsync(root, "changing", "Changing Post", "Original body.").GetAwaiter().GetResult();
        return root;
    }

    private protected static async Task WritePostAsync(string root, string slug, string title, string body)
    {
        await File.WriteAllTextAsync(
            Path.Combine(root, "content", $"{slug}.md"),
            $"""
            ---
            title: {title}
            createdAt: 2026-03-18
            ---

            {body}
            """);
    }

    private protected static async Task BuildAsync(string root, Action? onRender = null, string? derivedOutputs = null)
    {
        await using var app = CreateBuilder(root, onRender, derivedOutputs: derivedOutputs).BuildSite();
        await app.PublishAsync(Path.Combine(root, "dist"));
    }

    private protected static HostApplicationBuilder CreateBuilder(string root, Action? onRender = null, string directory = "content", bool serve = false,
        string? derivedOutputs = null)
    {
        var builder = TestSiteFactory.CreateSite(root, Path.Combine(root, "static"),
            outputPath: serve ? null : "dist", derivedOutputsPath: derivedOutputs);
        builder.Services.Configure<MarkdownOptions>(options => options.Pipeline.DocumentProcessed += _ => onRender?.Invoke());
        builder.AddMarkdownContent<FrontMatter>(options => options.Directory = directory);
        builder.RegisterContent<Post>(static _ => []);
        TestArticleContents.MapSite(builder);
        builder.AddPageParameters<MarkdownPostTestPage>(TestArticleContents.MarkdownPages);

        return builder;
    }
}
