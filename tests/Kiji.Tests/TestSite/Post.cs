namespace Kiji.Tests.TestSite;

public sealed record Post(string Slug, string Title, string Description, DateTimeOffset CreatedAt, params string[] Tags)
{
    public string Id => Slug + ".md";

    public static string TagSlug(string tag) => tag.ToLowerInvariant().Replace(' ', '-');
}
