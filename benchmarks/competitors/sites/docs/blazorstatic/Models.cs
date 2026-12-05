using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using BlazorStatic;

namespace DocsSite;

public sealed class DocFrontMatter : IFrontMatter
{
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
}

public sealed record SidebarItem(string Title, string Url)
{
    public static readonly IReadOnlyList<SidebarItem> All = JsonSerializer.Deserialize<SidebarItem[]>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Data", "sidebar.json")),
        new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
}

public sealed record TocItem(string Id, string Title, int Level);

public static partial class Toc
{
    public static IReadOnlyList<TocItem> Parse(string html) =>
        [.. Heading().Matches(html).Select(static match => new TocItem(
            match.Groups["id"].Value,
            WebUtility.HtmlDecode(Tag().Replace(match.Groups["text"].Value, string.Empty)).Trim(),
            int.Parse(match.Groups["level"].ValueSpan)))];

    [GeneratedRegex("""<h(?<level>[23]) id="(?<id>[^"]+)"[^>]*>(?<text>.*?)</h\k<level>>""", RegexOptions.Singleline)]
    private static partial Regex Heading();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();
}
