namespace Kiji;

/// <summary>A generated page other than the not-found page.</summary>
public sealed record SitePageInfo
{
    internal SitePageInfo(string relativePath, string outputRelativePath)
    {
        RelativePath = relativePath;
        OutputRelativePath = outputRelativePath.Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>The page path under <see cref="SiteInfo.BaseUrl"/>, such as <c>blog/my-post/</c>, or empty for the home page.</summary>
    public string RelativePath { get; }

    /// <summary>The file path in the output directory with <c>/</c> separators on every OS, such as <c>blog/my-post/index.html</c>.</summary>
    public string OutputRelativePath { get; }
}
