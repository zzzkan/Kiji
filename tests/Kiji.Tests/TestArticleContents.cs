using Kiji.Markdown;
using Kiji.Tests.TestSite;
using Kiji.Tests.TestSite.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace Kiji.Tests;

internal static class TestArticleContents
{
    public static SiteInfo CreateSiteInfo()
    {
        return CreateSiteInfo(new Uri("https://example.com"));
    }

    public static SiteInfo CreateSiteInfoWithBasePath()
    {
        return CreateSiteInfo(new Uri("https://example.com/kiji/"));
    }

    public static IEnumerable<object> MarkdownPages(IServiceProvider services)
    {
        return services.GetRequiredService<ContentCollection<MarkdownContent<FrontMatter>>>()
            .Select(static post => new { Slug = Path.GetFileNameWithoutExtension(post.Id), ContentKey = post.Id });
    }

    private static SiteInfo CreateSiteInfo(Uri baseUrl)
    {
        return new SiteInfo
        {
            BaseUrl = baseUrl,
            Name = "zzzkan.me",
            Description = "zzzkan.meです。",
            Language = "ja",
            Author = "zzzkan",
        };
    }

    public static void MapTestAssemblyPages(HostApplicationBuilder builder)
    {
        builder.AddPageParameters<HomePage>(static _ => [new { }]);
        builder.AddPageParameters<AboutPage>(static _ => [new { }]);
        builder.AddPageParameters<BlogIndexPage>(static _ => [new { }]);
    }

    public static void MapSite(HostApplicationBuilder builder)
    {
        builder.UseDefaultLayout<MainLayout>();
        MapTestAssemblyPages(builder);
        builder.UseNotFoundPage<NotFoundPage>();

        builder.AddPageParameters<PostPage>(static services => services.GetRequiredService<ContentCollection<Post>>()
            .Select(static post => new { post.Slug, ContentKey = post.Id }));
        builder.AddPageParameters<TagsPage>(static services => services.GetRequiredService<ContentCollection<Post>>()
            .SelectMany(static post => post.Tags.Select(Post.TagSlug))
            .Distinct()
            .Select(static slug => new { TagSlug = slug }));
    }
}
