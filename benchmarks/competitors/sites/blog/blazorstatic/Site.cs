using System.Security;
using BlazorStatic;
using BlazorStatic.Services;

namespace BlogSite;

public static class Site
{
    public const string Title = "BlazorStatic Base Blog";
    public const string Description = "I am writing about my experiences as a naval navel-gazer.";
    public static readonly DateTime Date = new(2022, 7, 29);

    public static List<Post<BlogFrontMatter>> Ordered(BlazorStaticContentService<BlogFrontMatter> blog) =>
        [.. blog.Posts.OrderBy(static post => post.Url, StringComparer.Ordinal)];

    public static readonly string IndexCss = Read("index.css");
    public static readonly string MessageBoxCss = Read("message-box.css");

    private static string Read(string name)
    {
        using var stream = typeof(Site).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

public static class Feed
{
    public static string Atom(BlazorStaticContentService<BlogFrontMatter> blog)
    {
        var posts = Site.Ordered(blog);
        var w = new System.Text.StringBuilder();
        w.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<feed xmlns=\"http://www.w3.org/2005/Atom\" xml:base=\"https://example.com/\">\n");
        w.Append($"\t<title>{Site.Title}</title>\n\t<subtitle>{Site.Description}</subtitle>\n\t<link href=\"https://example.com/feed/feed.xml\" rel=\"self\" />\n\t<link href=\"https://example.com/\" />\n\t<updated>2022-07-29T00:00:00Z</updated>\n\t<id>https://example.com/</id>\n\t<author><name>Your Name Here</name></author>\n");
        foreach (var post in Enumerable.Reverse(posts).Take(10))
        {
            var url = $"https://example.com/blog/{post.Url}";
            w.Append($"\t<entry>\n\t\t<title>{SecurityElement.Escape(post.FrontMatter.Title)}</title>\n\t\t<link href=\"{url}\" />\n\t\t<updated>2022-07-29T00:00:00Z</updated>\n\t\t<id>{url}</id>\n\t</entry>\n");
        }
        return w.Append("</feed>\n").ToString();
    }
}
