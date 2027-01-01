using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Resources;
using System.Runtime.Loader;

namespace Kiji.Tests;

internal static class TranslatedLibrary
{
    internal const string ResourceName = "Greeting";
    internal static readonly string[] Cultures = ["ja", "fr"];

    internal static Assembly Load(string translation)
    {
        var original = typeof(Testing.TestManifest).Assembly;
        var directory = Path.Combine(AppContext.BaseDirectory, "translated-library", translation);
        Directory.CreateDirectory(directory);
        var library = Path.Combine(directory, Path.GetFileName(original.Location));
        File.Copy(original.Location, library, overwrite: true);
        foreach (var culture in Cultures)
        {
            var satellite = Path.Combine(directory, culture, original.GetName().Name + ".resources.dll");
            Directory.CreateDirectory(Path.GetDirectoryName(satellite)!);
            File.WriteAllBytes(satellite, CreateSatellite(original.GetName(), culture, $"{translation} ({culture})"));
        }
        return new AssemblyLoadContext(translation).LoadFromAssemblyPath(library);
    }

    private static byte[] CreateSatellite(AssemblyName library, string culture, string translation)
    {
        var name = new AssemblyName(library.Name + ".resources") { Version = library.Version, CultureName = culture };
        var satellite = new PersistedAssemblyBuilder(name, typeof(object).Assembly);
        satellite.DefineDynamicModule(name.Name!);
        var metadata = satellite.GenerateMetadata(out var code, out _);
        metadata.AddManifestResource(ManifestResourceAttributes.Public, metadata.GetOrAddString($"{ResourceName}.{culture}.resources"), default, 0);

        using var stream = new MemoryStream();
        using var writer = new ResourceWriter(stream);
        writer.AddResource(ResourceName, translation);
        writer.Generate();
        var resources = new BlobBuilder();
        resources.WriteInt32((int)stream.Length);
        resources.WriteBytes(stream.ToArray());

        var image = new BlobBuilder();
        new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), code, managedResources: resources).Serialize(image);
        return image.ToArray();
    }
}
