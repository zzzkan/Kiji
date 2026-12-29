using Kiji.Incremental;
using Kiji.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kiji.Core.Tests;

public sealed class ContentCollectionTests
{
    [Fact]
    public async Task ConcurrentReaders_MaterializeContentOnlyOnce()
    {
        var calls = 0;
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var runtime = new ContentRuntime();
        var collection = Create(runtime, () =>
        {
            Interlocked.Increment(ref calls);
            entered.Set();
            Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
            return [new("shared", 1)];
        });
        Assert.Equal(0, calls);
        var first = Task.Run(() => collection["shared"]);
        Task<Item>? second = null;
        using var secondStarted = new ManualResetEventSlim();
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
            second = Task.Run(() => { secondStarted.Set(); return collection["shared"]; });
            Assert.True(secondStarted.Wait(TimeSpan.FromSeconds(10)));
        }
        finally { release.Set(); }
        var results = await Task.WhenAll(first, second!);
        Assert.Equal(1, calls);
        Assert.Same(results[0], results[1]);
        runtime.Invalidate();
        Assert.NotSame(results[0], collection["shared"]);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Collection_LooksItemsUpByIdCaseInsensitively()
    {
        var collection = FromItems(new("b", 2), new("a", 1));

        Assert.Equal(2, collection.Count);
        Assert.Equal(2, collection["b"].Order);
        Assert.True(collection.TryGetValue("A", out var found));
        Assert.Equal(1, found.Order);
        Assert.True(collection.Contains("B"));
        Assert.False(collection.Contains("missing"));
        Assert.Throws<KeyNotFoundException>(() => collection["missing"]);
    }

    [Fact]
    public void Enumeration_PreservesLoaderOrder()
    {
        var collection = FromItems(new("charlie", 1), new("alpha", 2), new("bravo", 3));

        Assert.Equal(["charlie", "alpha", "bravo"], collection.Select(static entry => entry.Slug));
        Assert.Equal([1, 2, 3], collection.Select(static item => item.Order));
    }

    [Fact]
    public void EmptyId_FailsNamingTheItem()
    {
        var collection = FromItems(new("ok", 1), new("   ", 2));

        var exception = Assert.Throws<InvalidOperationException>(() => collection.Count);

        Assert.Contains("empty ID", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DuplicateIds_FailMaterializationNamingBothItems()
    {
        var collection = FromItems(new("same", 1), new("SAME", 2));

        var exception = Assert.Throws<InvalidOperationException>(() => collection.Count);

        Assert.Contains("duplicate ID", exception.Message, StringComparison.Ordinal);
        Assert.Contains("SAME", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("enumerate", false)]
    [InlineData("count", false)]
    [InlineData("missing", false)]
    [InlineData("lookup", true)]
    [InlineData("contains", true)]
    public void Reads_RecordCollectionOrItemDependencies(string operation, bool itemDependency)
    {
        var collection = FromItems(new Item("one", 1));
        var recorder = new BuildDependencyRecorder();
        PageRenderContext.SetCurrent(new PageRenderContext
        {
            RoutePath = "/",
            Dependencies = recorder,
        });
        try
        {
            switch (operation)
            {
                case "enumerate": _ = collection.ToArray(); break;
                case "count": _ = collection.Count; break;
                case "missing": _ = collection.Contains("missing"); break;
                case "lookup": _ = collection["ONE"]; break;
                case "contains": _ = collection.Contains("one"); break;
            }
        }
        finally { PageRenderContext.SetCurrent(null); }
        var dependency = Assert.Single(recorder.Values);
        Assert.Equal(itemDependency, dependency.Key.EndsWith("/ONE", StringComparison.Ordinal));
    }

    private static ContentCollection<Item> FromItems(params Item[] items) => Create(new ContentRuntime(), () => items);

    private static ContentCollection<Item> Create(ContentRuntime runtime, Func<IReadOnlyList<Item>> load)
    {
        runtime.Attach(new ServiceCollection().BuildServiceProvider());
        return new(runtime, (_, _) => [.. load().Select(static item => new ContentEntry<Item>(item.Slug, item, "digest", "digest", null))], "items");
    }

    private sealed record Item(string Slug, int Order);
}
