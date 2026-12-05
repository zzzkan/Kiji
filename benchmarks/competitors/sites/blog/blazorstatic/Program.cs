using BlazorStatic;
using BlogSite;
using BlogSite.Components;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddBlazorStaticService(opt =>
{
    opt.ShouldGenerateSitemap = true;
    opt.SiteUrl = "https://example.com";
    opt.PagesToGenerate.Add(new PageToGenerate("/feed/feed.xml", "feed/feed.xml"));
}).AddBlazorStaticContentService<BlogFrontMatter>();
builder.Services.AddRazorComponents();

var app = builder.Build();
app.UseAntiforgery();
app.MapRazorComponents<App>();
app.MapGet("/feed/feed.xml", (BlazorStatic.Services.BlazorStaticContentService<BlogFrontMatter> blog) =>
    Results.Text(Feed.Atom(blog), "application/atom+xml"));
app.UseBlazorStaticGenerator(shutdownApp: !app.Environment.IsDevelopment());
app.Run();
