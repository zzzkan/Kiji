using System.Globalization;
using System.Text;
using System.Text.Json;
using Kiji.Paths;

namespace Kiji.Incremental;

internal static class RuntimeInputs
{
    internal static string Collect(string? runtimeConfigPath)
    {
        var culture = CultureInfo.CurrentCulture;
        var globalizationDataVersion = culture.CompareInfo.Version.FullVersion.ToString(CultureInfo.InvariantCulture);
        var builder = new StringBuilder();
        foreach (var value in new[] { culture.Name, CultureInfo.CurrentUICulture.Name, globalizationDataVersion,
            TimeZoneInfo.Local.ToSerializedString() }.Concat(ReadSettings(runtimeConfigPath)))
        {
            BuildFingerprint.AppendPart(builder, value);
        }
        return builder.ToString();
    }

    private static List<string> ReadSettings(string? runtimeConfigPath)
    {
        if (runtimeConfigPath is null) { return []; }
        using var document = JsonDocument.Parse(File.ReadAllBytes(runtimeConfigPath));
        return [.. document.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties").EnumerateObject()
            .Where(static setting => !SiteRuntimeMetadata.CheckoutSpecificSettings.Contains(setting.Name, StringComparer.Ordinal))
            .Select(static setting => setting.ToString())
            .Order(StringComparer.Ordinal)];
    }
}
