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
    internal const string Culture = "ja";
    internal const string ResourceName = "Greeting";

    internal static Assembly Load(string translation)
    {
        var original = typeof(Testing.TestManifest).Assembly;
        var directory = Path.Combine(AppContext.BaseDirectory, "translated-library", translation);
        Directory.CreateDirectory(Path.Combine(directory, Culture));
        var library = Path.Combine(directory, Path.GetFileName(original.Location));
        File.Copy(original.Location, library, overwrite: true);
        File.WriteAllBytes(Path.Combine(directory, Culture, original.GetName().Name + ".resources.dll"), CreateSatellite(original.GetName(), translation));
        return new AssemblyLoadContext(translation).LoadFromAssemblyPath(library);
    }

    private static byte[] CreateSatellite(AssemblyName library, string translation)
    {
        var name = new AssemblyName(library.Name + ".resources") { Version = library.Version, CultureName = Culture };
        var satellite = new PersistedAssemblyBuilder(name, typeof(object).Assembly);
        satellite.DefineDynamicModule(name.Name!);
        var metadata = satellite.GenerateMetadata(out var code, out _);
        metadata.AddManifestResource(ManifestResourceAttributes.Public, metadata.GetOrAddString($"{ResourceName}.{Culture}.resources"), default, 0);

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
