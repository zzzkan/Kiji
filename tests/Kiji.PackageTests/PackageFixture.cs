using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace Kiji.PackageTests;

public sealed class PackageFixture : IAsyncLifetime
{
    private FileStream? _lease;
    private ScenarioWatchdog? _watchdog;
    private string _repository = "";
    private string _root = "";
    private string _globalPackages = "";
    internal string PackageVersion { get; private set; } = "";
    private string _sdkVersion = "";
    private string? _dotnetRoot;
    internal string ConsumerFramework { get; private set; } = "";
    private string Work => Path.Combine(_root, "work");
    internal string Site => Path.Combine(Work, "Site");
    private string Packages => Path.Combine(_root, "packages");
    internal IEnumerable<string> LibraryAssemblyFiles => Directory.EnumerateFiles(
        Path.Combine(Packages, "kiji", PackageVersion.ToLowerInvariant(), "lib", "net10.0"), "*.dll");

    private readonly Dictionary<string, string?> _runtimePackages = new(StringComparer.Ordinal);
    internal string SkiaSharpVersion { get; private set; } = "";
    private string Template => Path.Combine(_repository, "tests", "Kiji.PackageTests", "Fixture");

    public async ValueTask InitializeAsync()
    {
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (repository is not null && !File.Exists(Path.Combine(repository.FullName, "Kiji.slnx"))) { repository = repository.Parent; }
        Assert.NotNull(repository);
        _repository = repository.FullName;
        _root = Path.Combine(_repository, "artifacts", "package-tests");
        _watchdog = new ScenarioWatchdog(Environment.GetEnvironmentVariable("KIJI_TEST_TRACE") is { Length: > 0 } trace ? trace : null);
        RunningCommand.Trace = _watchdog.Trace;
        var locations = await RunningCommand.RunAsync(_repository, "nuget", "locals", "global-packages", "--list");
        const string prefix = "global-packages: ";
        Assert.StartsWith(prefix, locations, StringComparison.Ordinal);
        _globalPackages = Path.GetFullPath(locations.Trim()[prefix.Length..]);
        Assert.False(string.Equals(Path.TrimEndingDirectorySeparator(_globalPackages), _root, StringComparison.OrdinalIgnoreCase)
            || _globalPackages.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "The global NuGet cache must be outside the test workspace.");
        Directory.CreateDirectory(_root);
        var deadline = DateTime.UtcNow.AddMinutes(3);
        while (_lease is null)
        {
            try { _lease = new FileStream(Path.Combine(_root, ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (DateTime.UtcNow < deadline) { await Task.Delay(200); }
        }
        try
        {
            await DeleteGeneratedFilesAsync();
            _sdkVersion = (await RunningCommand.RunAsync(_root, "--version")).Trim();
            var consumerSdk = Version.Parse(_sdkVersion.Split('-')[0]);
            ConsumerFramework = $"net{consumerSdk.Major}.{consumerSdk.Minor}";
            var feed = Feed;
            Directory.CreateDirectory(feed);
            string package;
            if (Environment.GetEnvironmentVariable("KIJI_TEST_PACKAGE") is { Length: > 0 } supplied)
            {
                package = Path.Combine(feed, Path.GetFileName(supplied));
                File.Copy(Path.GetFullPath(supplied), package);
                var version = Path.GetFileNameWithoutExtension(supplied)["Kiji.".Length..];
                foreach (var runtimePackage in Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(supplied))!, $"Kiji.Runtime.*.{version}.nupkg"))
                {
                    File.Copy(runtimePackage, Path.Combine(feed, Path.GetFileName(runtimePackage)));
                }
            }
            else
            {
                var buildConfiguration = typeof(PackageFixture).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()!.Configuration;
                await RunningCommand.RunAsync(_repository, "pack", "src/Kiji", "-c", buildConfiguration, "--no-build", "-o", feed);
                package = Directory.GetFiles(feed, "Kiji.*.nupkg").Single(path => !Path.GetFileName(path).StartsWith("Kiji.Runtime.", StringComparison.Ordinal));
            }
            using var archive = ZipFile.OpenRead(package);
            using var manifest = archive.Entries.Single(entry => entry.FullName.EndsWith(".nuspec", StringComparison.Ordinal)).Open();
            var metadata = XDocument.Load(manifest).Root!.Elements().Single(element => element.Name.LocalName == "metadata");
            Assert.Equal("Kiji", metadata.Elements().Single(element => element.Name.LocalName == "id").Value);
            PackageVersion = metadata.Elements().Single(element => element.Name.LocalName == "version").Value;
            using var graph = archive.GetEntry("runtime.json")!.Open();
            using var runtimeGraph = JsonDocument.Parse(graph);
            foreach (var runtime in runtimeGraph.RootElement.GetProperty("runtimes").EnumerateObject())
            {
                _runtimePackages[runtime.Name] = runtime.Value.GetProperty("Kiji").EnumerateObject()
                    .Select(dependency => dependency.Name).SingleOrDefault(id => id.StartsWith("Kiji.Runtime.", StringComparison.Ordinal));
            }
            SkiaSharpVersion = runtimeGraph.RootElement.GetProperty("runtimes").GetProperty("any").GetProperty("Kiji").GetProperty("SkiaSharp").GetString()!;
            foreach (var runtimePackage in _runtimePackages.Values.OfType<string>().Distinct())
            {
                Assert.True(File.Exists(Path.Combine(feed, $"{runtimePackage}.{PackageVersion}.nupkg")), $"{runtimePackage} was not packed.");
            }
            await PreparePackagesAsync(metadata, runtimeGraph, feed);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    private async Task PreparePackagesAsync(XElement metadata, JsonDocument runtimeGraph, string feed)
    {
        Write("Directory.Build.props", $"<Project><PropertyGroup><TargetFramework>{ConsumerFramework}</TargetFramework></PropertyGroup></Project>");
        Write("Directory.Build.targets", "<Project />");
        Write("Directory.Packages.props", "<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>");
        Write("NuGet.Config", "<configuration><packageSources><clear/><add key=\"nuget\" value=\"https://api.nuget.org/v3/index.json\"/></packageSources><fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>");
        var group = metadata.Elements().Single(element => element.Name.LocalName == "dependencies")
            .Elements().Single(element => (string?)element.Attribute("targetFramework") == "net10.0");
        var runtimeDependencies = runtimeGraph.RootElement.GetProperty("runtimes").EnumerateObject()
            .SelectMany(runtime => runtime.Value.GetProperty("Kiji").EnumerateObject())
            .Where(dependency => !dependency.Name.StartsWith("Kiji.", StringComparison.Ordinal))
            .Select(dependency => (Id: dependency.Name, Version: dependency.Value.GetString()!))
            .Distinct();
        var references = group.Elements().Select(dependency => (Id: dependency.Attribute("id")!.Value, Version: dependency.Attribute("version")!.Value))
            .Concat(runtimeDependencies)
            .Select(dependency => new XElement("PackageReference", new XAttribute("Include", dependency.Id), new XAttribute("Version", dependency.Version)));
        Write("restore/dependencies/Dependencies.csproj", new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk.Web"), new XElement("ItemGroup", references)).ToString());
        Write("restore/dependencies/Placeholder.razor", "@* Restore only; this project is never built. *@");
        string[] restore = ["restore", "restore/dependencies/Dependencies.csproj", "--packages", _globalPackages, "--configfile", Path.Combine(Work, "NuGet.Config")];
        await DotnetAsync(restore);
        if (ConsumerFramework != "net10.0")
        {
            await DotnetAsync([.. restore, "-p:TargetFramework=net10.0", $"-p:NetCoreTargetingPackRoot={WorkPath("no-installed-packs")}"]);
        }
        Write("restore/kiji/Kiji.csproj", $"""
            <Project Sdk="Microsoft.NET.Sdk"><ItemGroup>
              <PackageDownload Include="Kiji{string.Concat(_runtimePackages.Values.OfType<string>().Distinct().Select(id => ";" + id))}" Version="[{SecurityElement.Escape(PackageVersion)}]" />
            </ItemGroup></Project>
            """);
        await DotnetAsync("restore", "restore/kiji/Kiji.csproj", "--packages", Packages, "--source", feed, "--configfile", Path.Combine(Work, "NuGet.Config"));
    }

    internal async Task ScenarioAsync(Func<Task> action, string sdk = "Microsoft.NET.Sdk.Razor",
        [System.Runtime.CompilerServices.CallerMemberName] string scenario = "")
    {
        _watchdog?.Trace($"scenario {scenario} ({sdk}) starts");
        try
        {
            await DeleteOwnedAsync(Work);
            CopySources(Template, Work);
            Write("Directory.Build.props", $"""
                <Project><PropertyGroup>
                  <TargetFramework>{ConsumerFramework}</TargetFramework><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable>
                  <RestorePackagesPath>{SecurityElement.Escape(Packages)}</RestorePackagesPath>
                  <RestoreFallbackFolders>{SecurityElement.Escape(_globalPackages)}</RestoreFallbackFolders>
                  <CreateHardLinksForCopyLocalIfPossible>true</CreateHardLinksForCopyLocalIfPossible>
                  <KijiPackageVersion>{SecurityElement.Escape(PackageVersion)}</KijiPackageVersion>
                </PropertyGroup></Project>
                """);
            Write("Directory.Packages.props", "<Project><PropertyGroup><ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally></PropertyGroup></Project>");
            Write("Directory.Build.targets", "<Project />");
            Write("NuGet.Config", $"<configuration><packageSources><clear/><add key=\"local\" value=\"{SecurityElement.Escape(Feed)}\"/></packageSources><fallbackPackageFolders><clear/></fallbackPackageFolders></configuration>");
            Replace("Site/PackageSite.csproj", "Microsoft.NET.Sdk.Razor", sdk);
            foreach (var encoded in Directory.GetFiles(Work, "*.base64", SearchOption.AllDirectories))
            {
                File.WriteAllBytes(encoded[..^".base64".Length], Convert.FromBase64String(File.ReadAllText(encoded)));
            }
            await action();
            _watchdog?.Trace($"scenario {scenario} ({sdk}) passed; cleaning up");
        }
        catch (Exception exception)
        {
            _watchdog?.Trace($"scenario {scenario} ({sdk}) failed; cleaning up: {exception.Message.Split('\n')[0]}");
            throw;
        }
        finally
        {
            _dotnetRoot = null;
            await DeleteOwnedAsync(Work);
            _watchdog?.Trace($"scenario {scenario} ({sdk}) cleaned up");
        }
    }

    internal void Write(string relative, string text)
    {
        var path = Path.Combine(Work, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    internal string Feed => Path.Combine(_root, "feed");
    internal string WorkPath(string relative) => Path.Combine(Work, relative);

    internal void CopyProject(string from, string to) => CopySources(WorkPath(from), WorkPath(to));

    private static void CopySources(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(from, file);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or "dist")) { continue; }
            var destination = Path.Combine(to, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
    }

    internal void Replace(string relative, string before, string after)
    {
        var path = Path.Combine(Work, relative);
        File.WriteAllText(path, File.ReadAllText(path).Replace(before, after, StringComparison.Ordinal));
    }

    internal async Task<(string RuntimeIdentifier, string? RuntimePackage, string? Images)> ResolveRuntimePackageAsync(string project)
    {
        var output = await DotnetAsync("msbuild", project, "-getProperty:RuntimeIdentifier", "-getProperty:BundledRuntimeIdentifierGraphFile");
        using var properties = JsonDocument.Parse(output[output.IndexOf('{', StringComparison.Ordinal)..]);
        var runtimeIdentifier = properties.RootElement.GetProperty("Properties").GetProperty("RuntimeIdentifier").GetString()!;
        var graphFile = properties.RootElement.GetProperty("Properties").GetProperty("BundledRuntimeIdentifierGraphFile").GetString()!;
        using var sdkGraph = JsonDocument.Parse(File.ReadAllText(graphFile));
        var runtimes = sdkGraph.RootElement.GetProperty("runtimes");
        var pending = new Queue<string>([runtimeIdentifier]);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (pending.TryDequeue(out var runtime))
        {
            if (!visited.Add(runtime)) { continue; }
            if (_runtimePackages.TryGetValue(runtime, out var runtimePackage))
            {
                return (runtimeIdentifier, runtimePackage, runtimePackage is null ? null
                    : Path.Combine(Packages, runtimePackage.ToLowerInvariant(), PackageVersion.ToLowerInvariant(), "runtimes", runtimePackage["Kiji.Runtime.".Length..], "native", "kiji-r2r"));
            }
            if (runtimes.TryGetProperty(runtime, out var entry) && entry.TryGetProperty("#import", out var imports))
            {
                foreach (var import in imports.EnumerateArray()) { pending.Enqueue(import.GetString()!); }
            }
        }
        return (runtimeIdentifier, null, null);
    }

    internal async Task UseOnlyConsumerSdkAsync()
    {
        var sdks = await RunningCommand.RunAsync(_root, "--list-sdks");
        var installed = Path.GetDirectoryName(sdks.Split('\n').Single(line => line.StartsWith(_sdkVersion + " [", StringComparison.Ordinal)).Trim()[(_sdkVersion.Length + 2)..^1])!;
        var root = WorkPath("dotnet");
        CopySources(Path.Combine(installed, "sdk", _sdkVersion), Path.Combine(root, "sdk", _sdkVersion));
        var runtimes = ConsumerFramework["net".Length..] + ".*";
        foreach (var directory in ((string[])[Path.Combine(installed, "host", "fxr"), .. Directory.GetDirectories(Path.Combine(installed, "shared"))])
            .SelectMany(parent => Directory.GetDirectories(parent, runtimes)))
        {
            CopySources(directory, Path.Combine(root, Path.GetRelativePath(installed, directory)));
        }
        File.Copy(RunningCommand.HostPath(installed), RunningCommand.HostPath(root));
        _dotnetRoot = root;
    }

    internal Task<string> DotnetAsync(params string[] arguments) => RunningCommand.RunFromAsync(_dotnetRoot, Work, arguments);
    internal Task<string> PublishAsync(params string[] options) =>
        DotnetAsync(["publish", "Site/PackageSite.csproj", "-c", "Release", "-o", Path.Combine(Site, "dist"), .. options]);

    internal async Task WatchAsync(Func<HttpClient, Task> check, string project = "Site/PackageSite.csproj")
    {
        await using var command = RunningCommand.StartFrom(_dotnetRoot, Work, "watch", "--project", project, "--non-interactive", "--", "--urls", "http://127.0.0.1:0");
        try
        {
            using var client = new HttpClient
            { BaseAddress = await command.AddressAsync(), Timeout = TimeSpan.FromSeconds(15) };
            await check(client);
        }
        catch (Exception exception)
        {
            await command.StopAsync();
            throw new InvalidOperationException($"Consumer server failed.\n{command.Output}", exception);
        }
    }

    private async Task DeleteOwnedAsync(string path)
    {
        var full = Path.GetFullPath(path);
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) { throw new InvalidOperationException("Cleanup escaped package workspace."); }
        var elapsed = Stopwatch.StartNew();
        while (Directory.Exists(full))
        {
            try { Directory.Delete(full, recursive: true); return; }
            catch (Exception exception) when (OperatingSystem.IsWindows()
                && exception is IOException or UnauthorizedAccessException
                && (exception.HResult & 0xffff) is 5 or 32 or 33 or 145
                && elapsed.Elapsed < TimeSpan.FromSeconds(10))
            {
                if (exception is UnauthorizedAccessException) { ClearReadOnly(full); }
                await Task.Delay(100);
            }
        }
    }

    private static void ClearReadOnly(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            var attributes = File.GetAttributes(file);
            if (attributes.HasFlag(FileAttributes.ReadOnly)) { File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly); }
        }
    }

    private async Task DeleteGeneratedFilesAsync()
    {
        await DeleteOwnedAsync(Work);
        await DeleteOwnedAsync(Feed);
        await DeleteOwnedAsync(Packages);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_lease is null) { return; }
            try { await DeleteGeneratedFilesAsync(); }
            finally { await _lease.DisposeAsync(); _lease = null; }
        }
        finally
        {
            _watchdog?.Trace("fixture disposed");
            _watchdog?.Dispose();
            _watchdog = null;
        }
    }
}
