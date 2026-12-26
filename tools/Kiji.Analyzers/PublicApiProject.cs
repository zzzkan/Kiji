using Microsoft.CodeAnalysis.Diagnostics;

namespace Kiji.Analyzers;

internal static class PublicApiProject
{
    internal static bool IsPublicApi(this AnalyzerOptions options) =>
        options.AnalyzerConfigOptionsProvider.GlobalOptions.TryGetValue("build_property.KijiPublicApi", out var value)
        && string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
}
