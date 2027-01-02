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
    SiteInfo site,
    ContentPath contentPaths,
    IImageProcessor imageProcessor,
    MarkdownOptions contentOptions)
{
    private readonly MarkdownPipeline _pipeline = BuildPipeline(contentOptions);
    private readonly ConcurrentBag<PooledMarkdigRenderer> _rendererPool = [];
    private readonly string _outputPath = options.ImagesDirectory;
    private readonly string _basePath = new Uri(site.BaseUrl, "_images/").AbsolutePath;

    public async Task<string> ProcessBodyAsync(string filePath, string markdownBody, CancellationToken cancellationToken = default)
    {
        var document = global::Markdig.Markdown.Parse(markdownBody, _pipeline);
        cancellationToken.ThrowIfCancellationRequested();

        var imageUrls = new HashSet<string>(StringComparer.Ordinal);
        var otherUrls = new HashSet<string>(StringComparer.Ordinal);
        CollectUrls(document, imageUrls, otherUrls);
        RejectUnpublishedFiles(filePath, otherUrls);

        var imageInfoLookup = await MaterializeReferencedImagesAsync(filePath, imageUrls, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();

        return Render(document, new ResponsiveImageContext(imageInfoLookup, _basePath));
    }

    private void RejectUnpublishedFiles(string filePath, HashSet<string> urls)
    {
        if (PageRenderContext.Current is not { PublishedFiles: { } publishedFiles, Dependencies: { } dependencies } page) { return; }

        foreach (var url in urls)
        {
            if (RelativeFileLink.FindTarget(url, page.RoutePath, site.BaseUrl) is { } target && !publishedFiles.Contains(target, dependencies))
            {
                throw new InvalidOperationException(
                    $"'{url}' in Markdown file '{filePath}' leads to '/{target}' from page '{page.RoutePath}', but the site publishes no such file. "
                    + $"Of the files in a content directory, Kiji publishes only images in these formats: {string.Join(", ", LocalImageUrl.ImageExtensions)}. "
                    + "Link to a page by its URL, not its .md file, and put other files in wwwroot.");
            }
        }
    }

    private async Task<IReadOnlyDictionary<string, ProcessedImageInfo>> MaterializeReferencedImagesAsync(
        string filePath,
        HashSet<string> imageUrls,
        CancellationToken cancellationToken)
    {
        var imageInfoLookup = new Dictionary<string, ProcessedImageInfo>(StringComparer.Ordinal);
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
            var source = ResolveSourceFile(filePath, url);
            ProcessedImageInfo processed;
            try
            {
                processed = await ImageArtifactProcessor.ProcessAsync(
                    imageProcessor, source, _outputPath, options.ImageCacheDirectory, options.ImageWorkDirectory, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                throw new InvalidOperationException($"Image '{url}' referenced by '{filePath}' cannot be processed. {exception.Message}", exception);
            }

            foreach (var variant in processed.Variants)
            {
                pageContext.Dependencies?.AddOutput(Path.Combine(_outputPath, variant.FileName));
            }

            imageInfoLookup[url] = processed;
        }

        return imageInfoLookup;
    }

    private string ResolveSourceFile(string filePath, string url)
    {
        var referenceKey = ImageReferenceKey.FromMarkdownUrl(url);
        if (referenceKey.Length == 0 || Path.IsPathRooted(referenceKey))
        {
            throw new InvalidOperationException(
                $"Image reference '{url}' in '{filePath}' is not a resolvable relative path.");
        }

        try
        {
            return contentPaths.ResolveFile(
                Path.GetFullPath(referenceKey.Replace('/', Path.DirectorySeparatorChar), Path.GetDirectoryName(filePath)!));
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
            pooled = new PooledMarkdigRenderer(_pipeline);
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

    private static void CollectUrls(Block block, HashSet<string> imageUrls, HashSet<string> otherUrls)
    {
        switch (block)
        {
            case LeafBlock { Inline: not null } leafBlock:
                CollectUrls(leafBlock.Inline, imageUrls, otherUrls);
                break;

            case ContainerBlock containerBlock:
                foreach (var child in containerBlock)
                {
                    CollectUrls(child, imageUrls, otherUrls);
                }
                break;
        }
    }

    private static void CollectUrls(ContainerInline container, HashSet<string> imageUrls, HashSet<string> otherUrls)
    {
        for (var current = container.FirstChild; current is not null; current = current.NextSibling)
        {
            if (current is LinkInline { IsImage: true, Url: { } imageUrl } && LocalImageUrl.IsLocalImage(imageUrl))
            {
                imageUrls.Add(imageUrl);
            }
            else if (current is LinkInline link && (link.GetDynamicUrl?.Invoke() ?? link.Url) is { } url)
            {
                otherUrls.Add(url);
            }

            if (current is ContainerInline childContainer and not LinkInline { IsImage: true })
            {
                CollectUrls(childContainer, imageUrls, otherUrls);
            }
        }
    }
}
