namespace Kiji.Markdown;

internal static class LocalImageUrl
{
    internal static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".gif", ".webp"];

    public static bool IsRelative(string url) =>
        !url.StartsWith('/') && !url.StartsWith('#') && !Uri.TryCreate(url, UriKind.Absolute, out _);

    public static bool IsLocalImage(string url)
    {
        if (!IsRelative(url))
        {
            return false;
        }

        var extension = Path.GetExtension(ImageReferenceKey.FromMarkdownUrl(url).AsSpan());
        foreach (var imageExtension in ImageExtensions)
        {
            if (extension.Equals(imageExtension, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
