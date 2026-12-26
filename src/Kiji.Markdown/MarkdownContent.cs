using Kiji.Incremental;
using Kiji.Rendering;

namespace Kiji.Markdown;

/// <summary>A Markdown file: its front matter, and a body rendered on demand.</summary>
public sealed class MarkdownContent<TFrontMatter>
{
    private readonly Func<MarkdownContent<TFrontMatter>, CancellationToken, Task<string>> _renderAsync;

    private readonly Lock _renderLock = new();
    private Task<string>? _renderTask;
    private string? _frontMatterDependencyKey;
    private int _rendered;

    internal MarkdownContent(
        FileInfo fileInfo,
        TFrontMatter frontMatter,
        string body,
        Func<MarkdownContent<TFrontMatter>, CancellationToken, Task<string>> renderAsync,
        string? contentHash = null,
        string? path = null,
        string? frontMatterDigest = null)
    {
        ArgumentNullException.ThrowIfNull(fileInfo);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(renderAsync);

        SourcePath = fileInfo.FullName;
        Id = path ?? fileInfo.Name;
        ContentHash = contentHash ?? BuildFingerprint.HashFile(fileInfo.FullName);
        FrontMatterDigest = frontMatterDigest ?? ContentHash;
        FrontMatter = frontMatter;
        Body = body;
        _renderAsync = renderAsync;
    }

    internal string ContentHash { get; }

    internal string FrontMatterDigest { get; }

    internal bool WasRendered => Volatile.Read(ref _rendered) != 0;

    internal void TrackFrontMatter(string sourceId) =>
        _frontMatterDependencyKey = sourceId + "#front-matter/" + Id.ToUpperInvariant();

    /// <summary>The ID in its <see cref="ContentCollection{T}"/>: the file's path under the content directory with <c>/</c> separators, such as <c>posts/hello.md</c>. It is not a URL.</summary>
    public string Id { get; }

    internal string SourcePath { get; }

    internal string Body { get; }

    /// <summary>The parsed front matter.</summary>
    public TFrontMatter FrontMatter
    {
        get
        {
            var dependencies = PageRenderContext.Current?.Dependencies;
            if (_frontMatterDependencyKey is { } key)
            {
                dependencies?.AddValue(key, FrontMatterDigest);
            }
            else
            {
                dependencies?.AddFile(SourcePath, ContentHash);
            }
            return field;
        }
    }

    /// <summary>Renders the body as HTML, writing its image variants.</summary>
    public async ValueTask<string> RenderAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Exchange(ref _rendered, 1);
        var context = PageRenderContext.Current;
        var pageToken = context?.CancellationToken ?? default;
        using var linked = cancellationToken.CanBeCanceled && pageToken.CanBeCanceled && cancellationToken != pageToken
            ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, pageToken)
            : null;
        cancellationToken = linked?.Token ?? (cancellationToken.CanBeCanceled ? cancellationToken : pageToken);
        cancellationToken.ThrowIfCancellationRequested();
        context?.Dependencies?.AddFile(SourcePath, ContentHash);
        if (context?.Dependencies is not null)
        {
            var html = await _renderAsync(this, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return html;
        }

        return await GetSharedRender(context?.SharedRenders).WaitAsync(cancellationToken);
    }

    private Task<string> GetSharedRender(SharedRenderLifetime? lifetime)
    {
        if (_renderLock.IsHeldByCurrentThread)
        {
            throw new InvalidOperationException($"Markdown file '{SourcePath}' renders itself.");
        }

        lock (_renderLock)
        {
            if (_renderTask is null or { IsCompleted: true, IsCompletedSuccessfully: false })
            {
                _renderTask = lifetime is null
                    ? _renderAsync(this, CancellationToken.None)
                    : lifetime.RunAsync(token => _renderAsync(this, token));
            }

            return _renderTask;
        }
    }
}
