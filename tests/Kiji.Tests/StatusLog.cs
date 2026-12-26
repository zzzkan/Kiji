namespace Kiji.Tests;

internal sealed class StatusLog : StringWriter
{
    private readonly Lock _lock = new();

    public override void WriteLine(string? value)
    {
        lock (_lock) { base.WriteLine(value); }
    }

    public override string ToString()
    {
        lock (_lock) { return base.ToString(); }
    }

    internal async Task<string> WaitForAsync(string text, CancellationToken timeout)
    {
        while (!ToString().Contains(text, StringComparison.Ordinal) && !timeout.IsCancellationRequested)
        {
            await Task.Delay(20, CancellationToken.None);
        }
        return ToString();
    }
}
