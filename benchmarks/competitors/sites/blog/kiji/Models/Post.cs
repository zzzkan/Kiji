using Kiji.Markdown;

namespace BlogSite.Models;

public sealed class PostFrontMatter
{
    public string Title { get; init; } = string.Empty;
}

public sealed record Post(string Slug, MarkdownContent<PostFrontMatter> Content)
{
    public static readonly DateTimeOffset Date = new(2022, 7, 29, 0, 0, 0, TimeSpan.Zero);

    public string Title => Content.FrontMatter.Title;

    public static Post Create(MarkdownContent<PostFrontMatter> content) =>
        new(Path.GetFileNameWithoutExtension(content.Path), content);
}

public static class Css
{
    public static readonly string Index = Read("index.css");
    public static readonly string MessageBox = Read("message-box.css");

    private static string Read(string name)
    {
        using var stream = typeof(Css).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
