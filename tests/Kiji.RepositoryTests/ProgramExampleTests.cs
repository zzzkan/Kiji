using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Kiji.RepositoryTests;

public sealed partial class ProgramExampleTests
{
    private const string SdkImplicitUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;

    [Theory]
    [InlineData("README.md")]
    [InlineData("docs/content/api-kiji/index.md")]
    public void CompleteProgramCompilesAsWritten(string page)
    {
        var program = Assert.Single(CSharpBlock().Matches(RepositoryFiles.ReadText(page)).Select(match => match.Groups["code"].Value),
            code => code.Contains("StaticSite.CreateBuilder(", StringComparison.Ordinal));

        var cancellationToken = TestContext.Current.CancellationToken;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(LibraryAssemblies.Paths())
            .Select(path => MetadataReference.CreateFromFile(path));
        var errors = CSharpCompilation.Create(
                "Site",
                [
                    CSharpSyntaxTree.ParseText(SdkImplicitUsings, cancellationToken: cancellationToken),
                    CSharpSyntaxTree.ParseText(program, path: "Program.cs", cancellationToken: cancellationToken),
                ],
                references,
                new CSharpCompilationOptions(OutputKind.ConsoleApplication))
            .GetDiagnostics(cancellationToken)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToList();

        Assert.True(errors.Count == 0,
            $"A reader copies the complete Program.cs in {page}, and it does not compile:"
            + Environment.NewLine + string.Join(Environment.NewLine, errors));
    }

    [GeneratedRegex(@"^```csharp\n(?<code>.*?)^```$", RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex CSharpBlock();
}
