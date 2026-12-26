namespace Kiji.Markdown;

internal static class ImageReferenceKey
{
    public static string FromMarkdownUrl(string url)
    {
        var end = url.AsSpan().IndexOfAny('?', '#');
        var path = Uri.UnescapeDataString(end < 0 ? url : url[..end]).Replace('\\', '/');

        while (path.StartsWith("./", StringComparison.Ordinal))
        {
            path = path[2..];
        }

        return path;
    }
}
