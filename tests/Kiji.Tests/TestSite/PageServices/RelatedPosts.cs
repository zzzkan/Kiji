using Kiji.Markdown;

namespace Kiji.Tests.TestSite.PageServices;

public sealed class RelatedPosts(ContentCollection<MarkdownContent<FrontMatter>> posts, ContentRenderLog log, bool enabled)
{
    private readonly MarkdownContent<FrontMatter>[] _posts = [.. posts];

    public IEnumerable<string> GetSlugs(string id)
    {
        log.Record(id);
        var tags = enabled ? _posts.Single(post => post.Id == id).FrontMatter.Tags! : [];
        return _posts.Where(post => post.Id != id && post.FrontMatter.Tags!.Intersect(tags).Any())
            .Select(static post => Path.GetFileNameWithoutExtension(post.Id));
    }
}
