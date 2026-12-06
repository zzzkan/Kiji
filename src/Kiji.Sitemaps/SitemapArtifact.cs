using Kiji.Generation;

namespace Kiji.Sitemaps;

internal sealed class SitemapArtifact
{
    private const string NotFoundRelativePath = "404.html";
    private const string SitemapNamespace = "http://www.sitemaps.org/schemas/sitemap/0.9";

    private readonly List<string> _excludedPaths = [NotFoundRelativePath];

    public SitemapArtifact(IEnumerable<string>? excludedPaths = null)
    {
        if (excludedPaths is null)
        {
            return;
        }

        foreach (var path in excludedPaths)
        {
            string pagePath;
            try
            {
                pagePath = SiteInfo.NormalizeRelativePath(path, nameof(excludedPaths));
            }
            catch (ArgumentException exception)
            {
                throw new ArgumentException($"Excluded path '{path}' is not a valid site-relative path. {exception.Message}", nameof(excludedPaths), exception);
            }

            if (pagePath.AsSpan().IndexOfAny('?', '#') >= 0)
            {
                throw new ArgumentException($"Excluded path '{path}' names a page, so it cannot contain a query or fragment.", nameof(excludedPaths));
            }

            _excludedPaths.Add(pagePath);
        }
    }

    public async Task WriteAsync(Stream output, SiteOutputContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(context);

        cancellationToken.ThrowIfCancellationRequested();

        var site = context.Site;
        var excludedUrls = _excludedPaths
            .Select(path => site.ResolveUrl(path).AbsoluteUri)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pages = context.Pages
            .Select(page => (page.RelativePath, Url: site.ResolveUrl(page.RelativePath).AbsoluteUri))
            .Where(page => !excludedUrls.Contains(page.Url))
            .OrderBy(static page => page.RelativePath, StringComparer.OrdinalIgnoreCase);

        using var xml = new ChunkedXmlOutput(output);
        var writer = xml.Writer;
        writer.WriteStartDocument();
        writer.WriteStartElement(prefix: null, "urlset", SitemapNamespace);

        foreach (var (_, url) in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();

            writer.WriteStartElement(prefix: null, "url", ns: null);
            writer.WriteElementString(prefix: null, "loc", ns: null, url);
            writer.WriteEndElement();
            await xml.WriteChunkAsync(cancellationToken);
        }

        writer.WriteEndElement();
        await xml.CompleteAsync(cancellationToken);
    }
}
