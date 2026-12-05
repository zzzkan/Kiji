using BlazorStatic;
using DocsSite;
using DocsSite.Components;
using Markdig;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddBlazorStaticService(opt =>
{
    var pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().UseYamlFrontMatter();
    pipeline.Extensions.Add(new Bench.Highlighting.TintHighlightingExtension());
    opt.MarkdownPipeline = pipeline.Build();
}).AddBlazorStaticContentService<DocFrontMatter>(opt =>
{
    opt.ContentPath = Path.Combine("Content", "Docs");
    opt.PageUrl = "docs";
});
builder.Services.AddRazorComponents();

var app = builder.Build();
app.UseAntiforgery();
app.MapRazorComponents<App>();
app.UseBlazorStaticGenerator(shutdownApp: !app.Environment.IsDevelopment());
app.Run();
