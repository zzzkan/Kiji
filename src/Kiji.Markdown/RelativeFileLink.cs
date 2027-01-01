namespace Kiji.Markdown;

internal static class RelativeFileLink
{
    internal static string? FindTarget(string url, string routePath, Uri baseUrl)
    {
        if (!LocalImageUrl.IsRelative(url)
            || Path.GetExtension(ImageReferenceKey.FromMarkdownUrl(url).AsSpan()).IsEmpty
            || !Uri.TryCreate(new Uri(baseUrl, routePath.TrimStart('/')), url, out var target)
            || !target.AbsolutePath.StartsWith(baseUrl.AbsolutePath, StringComparison.Ordinal))
        {
            return null;
        }

        return Uri.UnescapeDataString(target.AbsolutePath[baseUrl.AbsolutePath.Length..]);
    }
}
