using Xunit;

namespace Kiji.Analyzers.Tests;

public sealed class UsingOrderAnalyzerTests
{
    private const string Namespaces = """

        namespace Sample.Images { internal static class Image { } }
        namespace Sample.Images.Skia { internal static class Skia { } }
        namespace Sample.Incremental { internal static class Cache { } }
        """;

    [Fact]
    public async Task ReportsUsingsSortedAsPlainText()
    {
        var diagnostics = await AnalyzerRun.DiagnosticsAsync(new UsingOrderAnalyzer(), """
            using Sample.Images.Skia;
            using Sample.Images;
            using Sample.Incremental;
            using System;
            """ + Namespaces);

        Assert.Equal(["KR0013", "KR0013"], diagnostics.Select(diagnostic => diagnostic.Id));
        Assert.Contains("'using Sample.Images;' belongs before 'using Sample.Images.Skia;'", diagnostics[0].GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'using System;' belongs before 'using Sample.Incremental;'", diagnostics[1].GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AcceptsGlobalSystemNamesStaticAndAliasesInOrder()
    {
        var diagnostics = await AnalyzerRun.DiagnosticsAsync(new UsingOrderAnalyzer(), """
            global using System.Text;
            global using Sample.Images;
            using System;
            using System.IO;
            using Sample.Images.Skia;
            using Sample.Incremental;
            using static System.Math;
            using static Sample.Incremental.Cache;
            using Cache = Sample.Incremental.Cache;
            using Image = Sample.Images.Image;
            """ + Namespaces);

        Assert.Empty(diagnostics);
    }
}
