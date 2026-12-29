using System.Text;
using Markdig;
using Markdig.Renderers;
using Markdig.Syntax;

namespace Kiji.Markdown;

internal sealed class PooledMarkdigRenderer
{
    private readonly StringBuilder _html = new();
    private readonly HtmlRenderer _renderer;
    private readonly ResponsiveImageWriter _imageWriter;

    internal PooledMarkdigRenderer(MarkdownPipeline pipeline)
    {
        _renderer = new HtmlRenderer(new StringWriter(_html));
        pipeline.Setup(_renderer);
        _imageWriter = new ResponsiveImageWriter(_renderer);
    }

    internal string Render(MarkdownDocument document, ResponsiveImageContext imageContext)
    {
        _html.Clear();
        _imageWriter.Context = imageContext;
        try
        {
            _renderer.Render(document);
            return _html.ToString();
        }
        finally
        {
            _imageWriter.Context = null;
        }
    }
}
