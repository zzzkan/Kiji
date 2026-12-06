using System.Globalization;
using Kiji.Generation;

namespace Kiji.Feeds;

internal sealed class RssFeedArtifact(
    Func<IServiceProvider, IEnumerable<FeedItem>> items,
    string outputRelativePath = "feed.xml")
{
    private const string AtomNamespace = "http://www.w3.org/2005/Atom";

    public async Task WriteAsync(Stream output, SiteOutputContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(context);

        cancellationToken.ThrowIfCancellationRequested();

        var site = context.Site;
        using var xml = new ChunkedXmlOutput(output);
        var writer = xml.Writer;
        writer.WriteStartDocument();
        writer.WriteStartElement(prefix: null, "rss", ns: null);
        writer.WriteAttributeString(prefix: null, "version", ns: null, "2.0");
        writer.WriteAttributeString("xmlns", "atom", ns: null, AtomNamespace);

        writer.WriteStartElement(prefix: null, "channel", ns: null);
        writer.WriteElementString(prefix: null, "title", ns: null, site.Name);
        writer.WriteElementString(prefix: null, "link", ns: null, site.BaseUrl.AbsoluteUri);
        writer.WriteElementString(prefix: null, "description", ns: null, site.Description);
        writer.WriteElementString(prefix: null, "language", ns: null, site.Language);

        var segments = outputRelativePath.Replace(Path.DirectorySeparatorChar, '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        var selfUrl = site.ResolveUrl(string.Join('/', segments.Select(Uri.EscapeDataString)));
        writer.WriteStartElement("atom", "link", AtomNamespace);
        writer.WriteAttributeString(prefix: null, "href", ns: null, selfUrl.AbsoluteUri);
        writer.WriteAttributeString(prefix: null, "rel", ns: null, "self");
        writer.WriteAttributeString(prefix: null, "type", ns: null, "application/rss+xml");
        writer.WriteEndElement();

        var pageUrls = context.Pages.Select(page => site.ResolveUrl(page.RelativePath).AbsoluteUri)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items(context.Services))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var pagePathEnd = item.RelativePath.AsSpan().IndexOfAny('?', '#');
            var pagePath = pagePathEnd < 0 ? item.RelativePath : item.RelativePath[..pagePathEnd];
            if (!pageUrls.Contains(site.ResolveUrl(pagePath).AbsoluteUri))
            {
                throw new InvalidOperationException(
                    $"Feed '{outputRelativePath}' has an item linking to '{item.RelativePath}', which is not a generated page.");
            }

            var itemUrl = site.ResolveUrl(item.RelativePath).AbsoluteUri;
            var pubDate = item.PublishedAt.UtcDateTime.ToString("r", CultureInfo.InvariantCulture);

            writer.WriteStartElement(prefix: null, "item", ns: null);
            writer.WriteElementString(prefix: null, "title", ns: null, item.Title);
            writer.WriteElementString(prefix: null, "link", ns: null, itemUrl);
            writer.WriteElementString(prefix: null, "guid", ns: null, itemUrl);
            writer.WriteElementString(prefix: null, "pubDate", ns: null, pubDate);
            writer.WriteElementString(prefix: null, "description", ns: null, item.Description);
            writer.WriteEndElement();
            await xml.WriteChunkAsync(cancellationToken);
        }

        writer.WriteEndElement();
        writer.WriteEndElement();
        await xml.CompleteAsync(cancellationToken);
    }
}
