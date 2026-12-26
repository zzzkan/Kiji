using System.Reflection;
using System.Runtime.CompilerServices;
using Kiji.Incremental;

namespace Kiji.Images;

internal static class ImageProcessorIdentity
{
    private static readonly ConditionalWeakTable<Assembly, string> Code = [];

    internal static string? Get(IImageProcessor processor)
    {
        if (processor.CacheIdentity is not { } settings || processor.GetType().Assembly.IsDynamic) { return null; }
        var code = Code.GetValue(processor.GetType().Assembly, static assembly =>
        {
            var dependencies = CodeIdentity.Collect([assembly]);
            return CodeIdentity.IsComplete(dependencies)
                ? BuildFingerprint.HashText(string.Join("\n", dependencies))
                : string.Empty;
        });
        if (code.Length == 0) { return null; }
        return BuildFingerprint.HashText(code + ":" + settings);
    }
}
