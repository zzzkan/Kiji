using System.Collections.Concurrent;
using Kiji.Generation;
using Kiji.Images;
using Kiji.Paths;
using Kiji.Rendering;
using Markdig;
using Markdig.Extensions.GenericAttributes;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Kiji.Markdown;

internal sealed class MarkdownProcessor(
    ResolvedSitePaths options,
    SiteExecutionPaths paths,
    SiteInfo site,
    ContentPath contentPaths,
    IImageProcessor imageProcessor,
    MarkdownOptions contentOptions)
{
    private readonly MarkdownPipeline _pipeline = BuildPipeline(contentOptions);
    private readonly ConcurrentBag<PooledMarkdigRenderer> _rendererPool = [];
    private readonly string _outputPath = Path.Combine(options.OutputDirectory, "_images");
    private readonly string _workDirectory = paths.ResolveImageWorkPath(options);
    private readonly string _basePath = new Uri(site.BaseUrl, "_images/").AbsolutePath;

    public async Task<string> ProcessBodyAsync(string filePath, string markdownBody, CancellationToken cancellationToken = default)
    {
        var document = global::Markdig.Markdown.Parse(markdownBody, _pipeline);
        cancellationToken.ThrowIfCancellationRequested();

        var imageInfoLookup = await MaterializeReferencedImagesAsync(filePath, document, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        return Render(document, new ResponsiveImageContext(imageInfoLookup, _basePath));
    }

    private async Task<IReadOnlyDictionary<string, ProcessedImageInfo>> MaterializeReferencedImagesAsync(
        string filePath,
        MarkdownDocument document,
        CancellationToken cancellationToken)
    {
        var imageInfoLookup = new Dictionary<string, ProcessedImageInfo>(StringComparer.Ordinal);
        var imageUrls = new HashSet<string>(StringComparer.Ordinal);
        CollectLocalImageUrls(document, imageUrls);
        if (imageUrls.Count == 0)
        {
            return imageInfoLookup;
        }

        var pageContext = PageRenderContext.Current
            ?? throw new InvalidOperationException(
                $"Markdown file '{filePath}' references local images and must be rendered within a page render, not in a content projection or a factory.");

        foreach (var url in imageUrls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var referenceKey = ImageReferenceKey.FromMarkdownUrl(url);
            var sourceFile = ResolveSourceFile(filePath, url, referenceKey, Path.GetDirectoryName(filePath)!);
            var processed = await ImageArtifactProcessor.ProcessAsync(
                imageProcessor, sourceFile, _outputPath, options.ImageCacheDirectory, _workDirectory, cancellationToken);

            foreach (var variant in processed.Variants)
            {
                pageContext.Dependencies?.AddOutput(Path.Combine(_outputPath, variant.FileName));
            }

            imageInfoLookup[referenceKey] = processed;
        }

        return imageInfoLookup;
    }

    private string ResolveSourceFile(string filePath, string url, string referenceKey, string sourceRoot)
    {
        if (referenceKey.Length == 0 || Path.IsPathRooted(referenceKey))
        {
            throw new InvalidOperationException(
                $"Image reference '{url}' in '{filePath}' is not a resolvable relative path.");
        }

        try
        {
            return contentPaths.ResolveFile(
                Path.GetFullPath(referenceKey.Replace('/', Path.DirectorySeparatorChar), sourceRoot));
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            throw new InvalidOperationException($"Image '{url}' referenced by '{filePath}' cannot be resolved. {exception.Message}", exception);
        }
    }

    private string Render(MarkdownDocument document, ResponsiveImageContext imageContext)
    {
        if (!_rendererPool.TryTake(out var pooled))
        {
            pooled = PooledMarkdigRenderer.Create(_pipeline);
        }

        var html = pooled.Render(document, imageContext);
        _rendererPool.Add(pooled);
        return html;
    }

    internal static MarkdownPipeline BuildPipeline(MarkdownOptions contentOptions)
    {
        var builder = contentOptions.Pipeline;
        var attributes = builder.Extensions.Find<GenericAttributesExtension>();
        if (attributes is not null)
        {
            builder.Extensions.Remove(attributes);
            builder.Extensions.Add(attributes);
        }

        return builder.Build();
    }

    private static void CollectLocalImageUrls(Block block, HashSet<string> urls)
    {
        switch (block)
        {
            case LeafBlock { Inline: not null } leafBlock:
                CollectLocalImageUrls(leafBlock.Inline, urls);
                break;

            case ContainerBlock containerBlock:
                foreach (var child in containerBlock)
                {
                    CollectLocalImageUrls(child, urls);
                }
                break;
        }
    }

    private static void CollectLocalImageUrls(ContainerInline container, HashSet<string> urls)
    {
        for (var current = container.FirstChild; current is not null; current = current.NextSibling)
        {
            switch (current)
            {
                case LinkInline { IsImage: true, Url: not null } linkInline when LocalImageUrl.IsLocalImage(linkInline.Url):
                    urls.Add(linkInline.Url);
                    break;

                case ContainerInline childContainer:
                    CollectLocalImageUrls(childContainer, urls);
                    break;
            }
        }
    }
}
