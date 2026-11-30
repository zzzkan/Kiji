using Kiji.Incremental;
using Xunit;

namespace Kiji.Tests;

public sealed partial class IncrementalBuildTests
{
    private static readonly Dictionary<string, Func<string, CachePublishRecorder, Task>> CachePublishScenarios = new(StringComparer.Ordinal)
    {
        ["changed"] = static async (root, recorder) =>
        {
            await WritePostAsync(root, "stable", "Changed", "Changed body.");
            await recorder.PublishAsync();
        },
        ["unchanged"] = static (_, recorder) => recorder.PublishAsync(),
        ["stamps"] = static async (root, recorder) =>
        {
            Directory.Delete(Path.Combine(root, "dist"), recursive: true);
            await recorder.PublishAsync();
        },
        ["concurrent"] = static async (root, recorder) =>
        {
            await WritePostAsync(root, "stable", "Changed", "Changed body.");
            await Task.WhenAll(recorder.PublishAsync(), recorder.PublishAsync());
        },
        ["render-failure"] = static async (root, recorder) =>
        {
            await WritePostAsync(root, "stable", "Changed", "Changed body.");
            await Assert.ThrowsAnyAsync<Exception>(() => recorder.PublishAsync(onRender: () => throw new InvalidOperationException("render failed")));
            await recorder.PublishAsync();
        },
        ["bundle-failure"] = static async (root, recorder) =>
        {
            await WritePostAsync(root, "stable", "Changed", "Changed body.");
            await Assert.ThrowsAnyAsync<Exception>(() => recorder.PublishAsync(failAfter: CachePublicationStep.BeginBundle));
            await recorder.PublishAsync();
        },
        ["manifest-failure"] = static async (root, recorder) =>
        {
            await WritePostAsync(root, "stable", "Changed", "Changed body.");
            await Assert.ThrowsAnyAsync<Exception>(() => recorder.PublishAsync(failAfter: CachePublicationStep.FinishBundle));
            await recorder.PublishAsync();
        },
        ["collect-failure"] = static async (root, recorder) =>
        {
            await WritePostAsync(root, "stable", "Changed", "Changed body.");
            await Assert.ThrowsAnyAsync<Exception>(() => recorder.PublishAsync(failAfter: CachePublicationStep.ReplaceManifest));
            await recorder.PublishAsync();
        },
    };

    public static TheoryData<string> CachePublishScenarioNames => [.. CachePublishScenarios.Keys];

    [Theory]
    [MemberData(nameof(CachePublishScenarioNames))]
    public async Task CachePublish_RecordsTheTraceTheModelReplays(string scenario)
    {
        var root = CreateSiteRoot("trace-" + scenario);
        await BuildAsync(root);
        var recorder = new CachePublishRecorder(root, (await ReadCacheManifest(root)).HtmlFile);

        await CachePublishScenarios[scenario](root, recorder);

        var expected = Path.Combine(AppContext.BaseDirectory, CachePublishTraceDirectory, scenario + ".trace");
        var actual = recorder.Trace;
        Assert.True(File.Exists(expected) && (await File.ReadAllTextAsync(expected)).ReplaceLineEndings("\n") == actual,
            $"The publication steps differ from {CachePublishTraceDirectory}/{scenario}.trace. If the protocol changed on purpose, "
            + "replace the file with the trace below and run java specs/Check.java CachePublish:\n" + actual);
    }

    [Fact]
    public void CachePublish_EveryCommittedTraceHasAScenario()
    {
        var committed = Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, CachePublishTraceDirectory), "*.trace")
            .Select(Path.GetFileNameWithoutExtension)
            .Order(StringComparer.Ordinal);
        Assert.Equal(CachePublishScenarios.Keys.Order(StringComparer.Ordinal), committed);
    }

    private const string CachePublishTraceDirectory = "specs/CachePublish/traces";

    private sealed class CachePublishRecorder(string root, string initialBundle)
    {
        private readonly Lock _gate = new();
        private readonly List<(string Attempt, string Event)> _events = [];
        private readonly Dictionary<string, string> _bundles = new(StringComparer.Ordinal) { [initialBundle] = "old" };
        private int _attempts;

        public string Trace
        {
            get
            {
                lock (_gate) { return string.Concat(_events.Select(static entry => entry.Event + "\n")); }
            }
        }

        public async Task PublishAsync(Action? onRender = null, CachePublicationStep? failAfter = null)
        {
            string? attempt = null;
            CachePublicationTrace.Observer.Value = (step, bundle) =>
            {
                lock (_gate)
                {
                    attempt ??= ((char)('a' + _attempts++)).ToString();
                    if (step == CachePublicationStep.BeginBundle) { _bundles.Add(bundle!, attempt); }
                    _events.Add((attempt, step switch
                    {
                        CachePublicationStep.ReuseBundle => $"ReuseBundle {attempt} {_bundles[bundle!]} FALSE",
                        CachePublicationStep.ReuseBundleWritingStamps => $"ReuseBundle {attempt} {_bundles[bundle!]} TRUE",
                        CachePublicationStep.CollectOne => $"CollectOne {attempt} {_bundles[bundle!]}",
                        _ when bundle is not null && _bundles[bundle] != attempt => throw new InvalidOperationException($"{step} {attempt} names another attempt's bundle."),
                        _ => $"{step} {attempt}",
                    }));
                }
                if (step == failAfter) { throw new IOException("Injected failure after " + step + "."); }
            };
            try
            {
                await BuildAsync(root, onRender);
            }
            catch
            {
                lock (_gate)
                {
                    var last = _events.FindLastIndex(entry => entry.Attempt == attempt);
                    Assert.Equal($"Release {attempt}", _events[last].Event);
                    _events[last] = (attempt!, $"Abort {attempt}");
                }
                throw;
            }
        }
    }
}
