using System.Reflection;

namespace Kiji.RepositoryTests;

internal static class LibraryAssemblies
{
    public static IReadOnlyList<string> Paths()
    {
        var configuration = typeof(LibraryAssemblies).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
        return [.. RepositoryFiles.List("src/*/*.csproj")
            .Select(project => Path.GetFileNameWithoutExtension(project))
            .Where(name => name != "Kiji.Runtime")
            .Select(name => Path.Combine(RepositoryFiles.Root, "src", name, "bin", configuration, "net10.0", $"{name}.dll"))];
    }
}
