using Xunit;

namespace Kiji.Analyzers.Tests;

public sealed class NamespaceLayerAnalyzerTests
{
    private const string TwoNamespaces = """
        namespace Sample.Low
        {
            internal static class Reader
            {
                public static int Read() => 1;
            }
        }

        namespace Sample.High
        {
            public static class Api
            {
                public static int Size => Sample.Low.Reader.Read();
            }

            internal static class Writer
            {
                public static int Size => Sample.Low.Reader.Read();
            }
        }
        """;

    [Fact]
    public async Task ReportsAnUpwardDependencyAgainstTheDeclaredLayers()
    {
        var diagnostics = await AnalyzerRun.DiagnosticsAsync(new NamespaceLayerAnalyzer(), TwoNamespaces, Library("Sample.High, Sample.Low"));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("KR0007", diagnostic.Id);
        Assert.Contains("'Writer' in Sample.High uses 'Reader' in Sample.Low", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AllowsDownwardDependenciesAndPublicTypes()
    {
        var diagnostics = await AnalyzerRun.DiagnosticsAsync(new NamespaceLayerAnalyzer(), TwoNamespaces, Library("Sample.Low, Sample.High"));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task RequiresLayersForALibraryWithSeveralInternalNamespaces()
    {
        var undeclared = await AnalyzerRun.DiagnosticsAsync(new NamespaceLayerAnalyzer(), TwoNamespaces, Library(""));
        var notALibrary = await AnalyzerRun.DiagnosticsAsync(new NamespaceLayerAnalyzer(), TwoNamespaces);

        Assert.Equal(["Sample.High", "Sample.Low"], undeclared.Select(diagnostic => diagnostic.GetMessage().Split(' ')[0]).Order(StringComparer.Ordinal));
        Assert.Empty(notALibrary);
    }

    private static Dictionary<string, string> Library(string layers) => new()
    {
        ["KijiPublicApi"] = "true",
        ["KijiNamespaceLayers"] = layers,
    };
}
