using System.Security.Cryptography;
using Kiji.Incremental;
using Microsoft.AspNetCore.WebUtilities;

namespace Kiji.Definition;

internal sealed record SiteArtifactRegistration(
    string OutputRelativePath,
    Func<Stream, SiteOutputContext, CancellationToken, Task> WriteAsync,
    bool PreserveUnchangedOutput = false,
    bool IndependentOfPages = false)
{
    internal async Task WriteFileAsync(string path, SiteOutputContext context, Task pagesRendered,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(path)!;
        if (!PreserveUnchangedOutput)
        {
            await pagesRendered;
            Directory.CreateDirectory(directory);
            using var file = new AtomicFile(path);
            await using (var output = OpenOutput(file.TemporaryPath))
            {
                await WriteAsync(output, context, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            file.Commit();
            return;
        }

        await using var buffer = new FileBufferingWriteStream(1024 * 1024, null, () => Directory.CreateDirectory(directory).FullName);
        using var hash = SHA256.Create();
        await using (var hashing = new CryptoStream(buffer, hash, CryptoStreamMode.Write, leaveOpen: true))
        {
            await WriteAsync(hashing, context, cancellationToken);
            await hashing.FlushFinalBlockAsync(cancellationToken);
        }
        await pagesRendered;
        if (BuildFingerprint.HashFile(path) == Convert.ToHexStringLower(hash.Hash!)) { return; }

        Directory.CreateDirectory(directory);
        using var changed = new AtomicFile(path);
        await using (var output = OpenOutput(changed.TemporaryPath))
        {
            await buffer.DrainBufferAsync(output, cancellationToken);
        }
        changed.Commit();
    }

    private static FileStream OpenOutput(string path) =>
        new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 64 * 1024, useAsync: true);
}
