namespace Kiji.Feeds.Tests;

internal sealed class WriteSizeRecordingStream : MemoryStream
{
    public int LargestWrite { get; private set; }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        LargestWrite = Math.Max(LargestWrite, buffer.Length);
        return base.WriteAsync(buffer, cancellationToken);
    }
}
