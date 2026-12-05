using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Tint;
using Tint.Grammars;
using Tint.Themes;

namespace Bench.Highlighting;

public sealed class TintHighlightingExtension : IMarkdownExtension
{
    private static readonly Dictionary<string, string> Scopes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["js"] = "source.js", ["ts"] = "source.ts", ["csharp"] = "source.cs", ["yaml"] = "source.yaml",
        ["bash"] = "source.shell", ["json"] = "source.json", ["html"] = "text.html.basic",
    };

    private static readonly GrammarRegistry Registry = CreateRegistry();
    private static readonly Theme DarkPlus = Theme.FromSource(TintThemes.DarkPlus);
    private static readonly ThreadLocal<Dictionary<string, Highlighter>> Highlighters = new(static () => new(StringComparer.Ordinal));

    private static GrammarRegistry CreateRegistry()
    {
        var registry = new GrammarRegistry();
        registry.Add([.. TintGrammars.All]);
        return registry;
    }

    public void Setup(MarkdownPipelineBuilder pipeline) { }

    public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
    {
        if (renderer is HtmlRenderer html && html.ObjectRenderers.FindExact<CodeBlockRenderer>() is { } fallback)
        {
            html.ObjectRenderers.Replace<CodeBlockRenderer>(new TintCodeBlockRenderer(fallback));
        }
    }

    private sealed class TintCodeBlockRenderer(CodeBlockRenderer fallback) : HtmlObjectRenderer<CodeBlock>
    {
        protected override void Write(HtmlRenderer renderer, CodeBlock block)
        {
            if (block is FencedCodeBlock { Info: { } info } && Scopes.TryGetValue(info, out var scope))
            {
                var highlighters = Highlighters.Value!;
                if (!highlighters.TryGetValue(scope, out var highlighter))
                {
                    highlighter = Registry.CreateHighlighter(scope, DarkPlus);
                    highlighters[scope] = highlighter;
                }
                renderer.EnsureLine();
                renderer.Write(highlighter.ToHtml(block.Lines.ToString()));
                renderer.EnsureLine();
                return;
            }
            fallback.Write(renderer, block);
        }
    }
}
