using System.Reflection;

namespace Kiji.Incremental;

internal static class CodeIdentity
{
    private const string Unavailable = ":unavailable";
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Assembly, Lazy<List<string>>> CodeDependencies = [];

    internal static IReadOnlyList<string> Collect(IEnumerable<Assembly> roots)
    {
        return [.. roots.Distinct().SelectMany(root => CodeDependencies.GetValue(root,
                static root => new Lazy<List<string>>(() => CollectAssemblyDependencies(root))).Value)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    internal static bool IsComplete(IReadOnlyList<string> codeDependencies) =>
        !codeDependencies.Any(static input => input.EndsWith(Unavailable, StringComparison.Ordinal));

    private static List<string> CollectAssemblyDependencies(Assembly root)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var fingerprints = new List<string>();
        var queue = new Queue<Assembly>([root]);
        var cultureDirectories = new Dictionary<string, string[]>(StringComparer.Ordinal);

        while (queue.TryDequeue(out var assembly))
        {
            var name = assembly.GetName().Name ?? string.Empty;
            if (!visited.Add(name))
            {
                continue;
            }

            if (assembly.IsDynamic || string.IsNullOrEmpty(assembly.Location))
            {
                fingerprints.Add($"{name}{Unavailable}");
                continue;
            }
            var mvid = assembly.ManifestModule.ModuleVersionId;
            fingerprints.Add(mvid == Guid.Empty ? $"{name}{Unavailable}" : $"{name}:mvid:{mvid:N}");
            AddSatellites(name, Path.GetDirectoryName(assembly.Location)!);

            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (visited.Contains(reference.Name ?? string.Empty))
                {
                    continue;
                }

                try
                {
                    queue.Enqueue(Assembly.Load(reference));
                }
                catch (Exception exception) when (exception is FileNotFoundException or FileLoadException or BadImageFormatException)
                {
                    visited.Add(reference.Name ?? string.Empty);
                    fingerprints.Add($"{reference.Name}{Unavailable}");
                }
            }
        }

        fingerprints.Sort(StringComparer.Ordinal);
        return fingerprints;

        void AddSatellites(string name, string directory)
        {
            if (!cultureDirectories.TryGetValue(directory, out var cultures))
            {
                cultureDirectories[directory] = cultures = Directory.GetDirectories(directory);
            }
            foreach (var culture in cultures)
            {
                var satellite = Path.Combine(culture, name + ".resources.dll");
                if (File.Exists(satellite))
                {
                    fingerprints.Add($"{name}:{Path.GetFileName(culture)}:{BuildFingerprint.HashFile(satellite)}");
                }
            }
        }
    }
}
