using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Kiji.Incremental;
using Kiji.Rendering;

namespace Kiji;

/// <summary>Site content, loaded on first use and tracked for incremental builds. Resolve it through DI.</summary>
/// <remarks>A Markdown ID is its path under the content directory, such as <c>posts/hello.md</c>; it is not a URL.</remarks>
public sealed class ContentCollection<T> : IReadOnlyCollection<T>
    where T : class
{
    private readonly string _sourceId;
    private readonly ContentRuntime _runtime;
    private readonly Func<IServiceProvider, string, IReadOnlyList<ContentEntry<T>>> _load;

    internal ContentCollection(
        ContentRuntime runtime,
        Func<IServiceProvider, string, IReadOnlyList<ContentEntry<T>>> load,
        string contentSetScope)
    {
        _runtime = runtime;
        _load = load;
        _sourceId = typeof(T).FullName + ":" + contentSetScope;
        runtime.Dependencies.Register(_sourceId, CollectionDigest);
        runtime.Dependencies.RegisterSource(_sourceId, key => Materialized.Index.GetValueOrDefault(key).Digest);
        runtime.Dependencies.RegisterSource(DependencyCatalog.FrontMatterSource(_sourceId), id => Materialized.Index.GetValueOrDefault(id).FrontMatterDigest);
    }

    /// <inheritdoc/>
    public int Count => Observed.Entries.Count;

    /// <summary>The item with this ID, ignoring case.</summary>
    /// <exception cref="KeyNotFoundException">No item has the ID.</exception>
    public T this[string id] => TryGetValue(id, out var item)
        ? item
        : throw new KeyNotFoundException($"Content item with ID '{id}' was not found.");

    /// <summary>Finds the item with this ID, ignoring case.</summary>
    public bool TryGetValue(string id, [NotNullWhen(true)] out T? item)
    {
        ArgumentNullException.ThrowIfNull(id);

        var materialized = Materialized;
        if (!materialized.Index.TryGetValue(id, out var entry))
        {
            MarkContentSetDependency();
            item = null;
            return false;
        }

        item = entry.Item;
        PageRenderContext.Current?.Dependencies?.AddValue(DependencyCatalog.ItemKey(_sourceId, id), entry.Digest);
        return true;
    }

    /// <summary>Whether an item has this ID, ignoring case.</summary>
    public bool Contains(string id)
    {
        return TryGetValue(id, out _);
    }

    /// <inheritdoc/>
    public IEnumerator<T> GetEnumerator()
    {
        return Observed.Entries.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    private MaterializedContent Materialized => _runtime.GetOrMaterialize(this, Materialize);

    private MaterializedContent Observed
    {
        get
        {
            MarkContentSetDependency();
            return Materialized;
        }
    }

    private void MarkContentSetDependency()
    {
        PageRenderContext.Current?.Dependencies?.AddValue(_sourceId, CollectionDigest());
    }

    private string? CollectionDigest()
    {
        return Materialized.CollectionDigest.Value;
    }

    private MaterializedContent Materialize(IServiceProvider services)
    {
        var page = PageRenderContext.Current;
        PageRenderContext.SetCurrent(null);
        IReadOnlyList<ContentEntry<T>> loaded;
        try { loaded = _load(services, _sourceId); }
        finally { PageRenderContext.SetCurrent(page); }

        var index = new Dictionary<string, ContentEntry<T>>(loaded.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in loaded)
        {
            if (string.IsNullOrWhiteSpace(entry.Id))
            {
                throw new InvalidOperationException(
                    $"The internal content loader for '{typeof(T).Name}' produced an empty ID.");
            }

            var digest = entry.Digest is null ? null : $"{entry.Id.Length}:{entry.Id}:{entry.Digest}";
            if (!index.TryAdd(entry.Id, entry with { Digest = digest }))
            {
                throw new InvalidOperationException(
                    $"The internal content loader for '{typeof(T).Name}' produced duplicate ID '{entry.Id}'.");
            }

            _runtime.RegisterItem(entry.Item, _sourceId, entry.Id, digest);
        }

        return new MaterializedContent(loaded, index);
    }

    private sealed class MaterializedContent(IReadOnlyList<ContentEntry<T>> loaded, Dictionary<string, ContentEntry<T>> index)
    {
        public Lazy<string?> CollectionDigest { get; } = new(() =>
        {
            var builder = new StringBuilder();
            foreach (var entry in loaded)
            {
                if (entry.ProjectionDigest is not { } digest) { return null; }
                BuildFingerprint.AppendPart(builder, entry.Id);
                BuildFingerprint.AppendPart(builder, digest);
            }
            return BuildFingerprint.HashText(builder.ToString());
        });

        public IReadOnlyList<T> Entries { get; } = [.. loaded.Select(static entry => entry.Item)];

        public Dictionary<string, ContentEntry<T>> Index { get; } = index;
    }
}
