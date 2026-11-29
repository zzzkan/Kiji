using System.Threading;
using System.Diagnostics.CodeAnalysis;
using B = System.Text.StringBuilder;
using A = System.Text.Encoding;
using static System.Math;
using static System.Convert;
using Kiji.Paths;
using System.Text;

namespace Kiji;


internal sealed class ProbeViolations
{

    [SuppressMessage("Design", "CA1031")]
    internal static async Task<int> ReadAsync(string path)
    {
        await Task.Yield();
        return path.Length;
    }

    internal static Task<int> DisposeTooEarly(string path)
    {
        using var stream = File.OpenRead(path);
        return stream.ReadAsync(new byte[1]).AsTask();
    }

    internal static TimeSpan Implicit(DateTime start) => start - DateTimeOffset.UtcNow;

    internal static void Forget() => ReadAsync("x");

}

internal sealed class SecondType;
