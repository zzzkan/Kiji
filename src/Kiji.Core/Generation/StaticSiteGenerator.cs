using System.Collections.Concurrent;
using Kiji.Diagnostics;
using Kiji.Incremental;
using Kiji.Paths;
using Kiji.Rendering;
using Microsoft.Extensions.Logging;

namespace Kiji.Generation;

internal static class StaticSiteGenerator
{
    internal static async Task<IReadOnlyList<RenderedPage>> RenderPagesAsync(
        OutputTree output,
        IReadOnlyList<PageRenderRequest> pageRequests,
        Func<PageRenderRequest, TextWriter, CancellationToken, Task> renderPageAsync,
        IReadOnlyDictionary<string, BuildManifestPage> previousPages,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var outputDirectories = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        var rendered = new RenderedPage[pageRequests.Count];

        await Parallel.ForEachAsync(
            Enumerable.Range(0, pageRequests.Count),
            new ParallelOptions
            {
                MaxDegreeOfParallelism = Environment.ProcessorCount,
                CancellationToken = cancellationToken,
            },
            async (index, ct) =>
            {
                var request = pageRequests[index];
                var fullPath = PathContainment.ResolveUnderRoot(output.Root, request.OutputRelativePath, "Page output path");

                using var writer = new PooledUtf8TextWriter();
                await renderPageAsync(request, writer, ct);
                var outputHash = writer.GetContentHash();

                var previous = previousPages.GetValueOrDefault(request.OutputRelativePath);
                var written = output.Created
                    || (previous is not null && previous.OutputHash != outputHash)
                    || (!output.StampMatches(fullPath, previous?.Stamp) && !(File.Exists(fullPath) && writer.MatchesFile(fullPath)));
                if (written)
                {
                    var directory = Path.GetDirectoryName(fullPath)!;
                    if (!outputDirectories.ContainsKey(directory))
                    {
                        Directory.CreateDirectory(directory);
                        outputDirectories.TryAdd(directory, 0);
                    }
                    writer.WriteToFile(fullPath);
                    logger.PageGenerated(fullPath);
                }
                else { logger.PageUnchanged(fullPath); }

                rendered[index] = new RenderedPage(request, outputHash, written, writer.ToArray(),
                    output.Created ? OutputStamp.Read(fullPath) : null);
            });

        return rendered;
    }
}
