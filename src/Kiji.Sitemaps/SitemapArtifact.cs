using Kiji.Generation;

namespace Kiji.Sitemaps;

internal sealed class SitemapArtifact
{
    private const string SitemapNamespace = "http://www.sitemaps.org/schemas/sitemap/0.9";

    private readonly List<string> _excludedPaths = [];

    public SitemapArtifact(IEnumerable<string>? excludedPaths)
    {
        foreach (var path in excludedPaths ?? [])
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
        cancellationToken.ThrowIfCancellationRequested();

        var site = context.Site;
        var pagesByPath = context.Pages.ToLookup(
            page => site.GetComparablePath(page.RelativePath), StringComparer.OrdinalIgnoreCase);
        var unmatchedPaths = _excludedPaths
            .Where(path => !pagesByPath.Contains(site.GetComparablePath(path)))
            .ToArray();
        if (unmatchedPaths.Length > 0)
        {
            throw new InvalidOperationException(
                $"The sitemap's excludedPaths match no generated page: {string.Join(", ", unmatchedPaths.Select(static path => $"'{path}'"))}. "
                + "Write each path as it appears in the page URL, such as 'preview/'.");
        }

        var pages = context.Pages
            .Except(_excludedPaths.SelectMany(path => pagesByPath[site.GetComparablePath(path)]))
            .Select(page => (page.RelativePath, Url: site.ResolveUrl(page.RelativePath).AbsoluteUri))
            .OrderBy(static page => page.RelativePath, StringComparer.OrdinalIgnoreCase);

        using var xml = new ChunkedXmlOutput(output);
        var writer = xml.Writer;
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
