using BlogSite.Layout;
using BlogSite.Models;
using BlogSite.Pages;
using Kiji;
using Kiji.Feeds;
using Kiji.Markdown;
using Kiji.Sitemaps;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = StaticSite.CreateBuilder(args);
builder.UseSiteInfo(new SiteInfo
{
    BaseUrl = new Uri("https://example.com/"),
    Name = "Kiji Base Blog",
    Description = "I am writing about my experiences as a naval navel-gazer.",
    Language = "en",
    Author = "Your Name Here",
});
builder.UseDefaultLayout<MainLayout>();
builder.UseNotFoundPage<NotFoundPage>();
builder.AddMarkdownContent<PostFrontMatter, Post>(Post.Create);
builder.AddPageParameters<PostPage>(static services =>
{
    var posts = Posts.Ordered(services);
    return posts.Select((post, index) => new
    {
        post.Slug,
        Post = post,
        Previous = index > 0 ? posts[index - 1] : null,
        Next = index + 1 < posts.Length ? posts[index + 1] : null,
    });
});
builder.AddRssFeed(static services => Posts.Ordered(services).Reverse().Take(10)
    .Select(static post => new FeedItem(post.Title, post.Title, Post.Date, $"blog/{post.Slug}/")), "feed/feed.xml");
builder.AddSitemap();

await builder.Build().RunAsync();

static class Posts
{
    public static Post[] Ordered(IServiceProvider services) =>
        [.. services.GetRequiredService<ContentCollection<Post>>().OrderBy(static post => post.Slug, StringComparer.Ordinal)];
}
