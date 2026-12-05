using DocsSite;
using DocsSite.Layout;
using DocsSite.Pages;
using Kiji;
using Kiji.Markdown;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = StaticSite.CreateBuilder(args);
builder.UseSiteInfo(new SiteInfo { BaseUrl = new Uri("https://example.com/"), Name = "Docs", Language = "en" });
builder.UseDefaultLayout<MainLayout>();
builder.Services.Configure<MarkdownOptions>(static options => options.Pipeline.Extensions.Add(new Bench.Highlighting.TintHighlightingExtension()));
builder.AddMarkdownContent<DocFrontMatter, Doc>(Doc.Create, static options => options.Directory = "content/docs");
builder.AddPageParameters<DocPage>(static services =>
    services.GetRequiredService<ContentCollection<Doc>>().Select(static doc => new { doc.Slug, Doc = doc }));

await builder.Build().RunAsync();
