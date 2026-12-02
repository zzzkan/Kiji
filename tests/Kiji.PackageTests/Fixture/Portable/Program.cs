using Kiji;
using Kiji.Markdown;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Portable;

var builder = StaticSite.CreateBuilder(args);
builder.UseSiteInfo(new SiteInfo { Name = "Portable", BaseUrl = new Uri("https://example.test/") });
builder.AddMarkdownContent<FrontMatter>();
builder.AddPageParameters<Article>(services => services
    .GetRequiredService<ContentCollection<MarkdownContent<FrontMatter>>>()
    .Select(entry => new { Slug = Path.GetFileNameWithoutExtension(entry.Path), Content = entry }));

await builder.Build().RunAsync();

namespace Portable
{
    public sealed class FrontMatter
    {
        public string? Title { get; set; }
    }
}
