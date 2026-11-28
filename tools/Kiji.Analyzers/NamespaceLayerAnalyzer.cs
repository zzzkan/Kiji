using System.Collections.Concurrent;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Kiji.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NamespaceLayerAnalyzer : DiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Rule = new(
        id: "KR0007",
        title: "Internal namespaces follow the project's declared layers",
        messageFormat: "{0}",
        category: "Repository",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "A library whose internal types span several namespaces lists them from the bottom in KijiNamespaceLayers, separated by commas; an internal type uses internal types only from its own or a lower layer. Public types are the API and are exempt.",
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var options = start.Options.AnalyzerConfigOptionsProvider.GlobalOptions;
            if (!options.TryGetValue("build_property.KijiPublicApi", out var publicApi) || publicApi != "true")
            {
                return;
            }

            var layers = options.TryGetValue("build_property.KijiNamespaceLayers", out var value) && !string.IsNullOrWhiteSpace(value)
                ? [.. value.Split([','], StringSplitOptions.RemoveEmptyEntries).Select(static layer => layer.Trim())]
                : new List<string>();
            var edges = new ConcurrentDictionary<(string From, string To), (string Source, string Target, Location Location)>();
            var namespaces = new ConcurrentDictionary<string, Location>();
            start.RegisterSymbolAction(symbol =>
            {
                if (symbol.Symbol is INamedTypeSymbol { ContainingType: null } type && !IsApi(type) && !type.IsImplicitlyDeclared && type.Locations.Length > 0)
                {
                    namespaces.TryAdd(type.ContainingNamespace.ToDisplayString(), type.Locations[0]);
                }
            }, SymbolKind.NamedType);
            start.RegisterSyntaxNodeAction(node => Record(node, edges), SyntaxKind.IdentifierName, SyntaxKind.GenericName);
            start.RegisterCompilationEndAction(end => Report(end, layers, edges, namespaces));
        });
    }

    private static void Record(SyntaxNodeAnalysisContext context,
        ConcurrentDictionary<(string From, string To), (string Source, string Target, Location Location)> edges)
    {
        var source = TopLevel(context.ContainingSymbol as INamedTypeSymbol ?? context.ContainingSymbol?.ContainingType);
        if (source is null || IsApi(source)) { return; }
        var from = source.ContainingNamespace.ToDisplayString();
        var info = context.SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken);
        var symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault();
        var target = TopLevel(symbol as INamedTypeSymbol ?? symbol?.ContainingType);
        if (target is null || IsApi(target)
            || !SymbolEqualityComparer.Default.Equals(target.ContainingAssembly, context.Compilation.Assembly)) { return; }
        var to = target.ContainingNamespace.ToDisplayString();
        if (from != to) { edges.TryAdd((from, to), (source.Name, target.Name, context.Node.GetLocation())); }
    }

    private static void Report(CompilationAnalysisContext context, List<string> layers,
        ConcurrentDictionary<(string From, string To), (string Source, string Target, Location Location)> edges,
        ConcurrentDictionary<string, Location> namespaces)
    {
        if (layers.Count == 0 && namespaces.Count < 2)
        {
            return;
        }

        foreach (var unlisted in namespaces.Where(ns => !layers.Contains(ns.Key)).OrderBy(static ns => ns.Key, StringComparer.Ordinal))
        {
            context.ReportDiagnostic(Diagnostic.Create(Rule, unlisted.Value,
                $"{unlisted.Key} holds internal types but is not in KijiNamespaceLayers. List the project's internal namespaces from the bottom in its KijiNamespaceLayers property"));
        }

        foreach (var edge in edges.OrderBy(static edge => edge.Key.From, StringComparer.Ordinal).ThenBy(static edge => edge.Key.To, StringComparer.Ordinal))
        {
            var from = layers.IndexOf(edge.Key.From);
            var to = layers.IndexOf(edge.Key.To);
            if (from < 0 || to < 0 || to < from) { continue; }
            context.ReportDiagnostic(Diagnostic.Create(Rule, edge.Value.Location,
                $"'{edge.Value.Source}' in {edge.Key.From} uses '{edge.Value.Target}' in {edge.Key.To}, which is above it in KijiNamespaceLayers. Move the type to the layer it belongs to, or move what both use below them"));
        }
    }

    private static INamedTypeSymbol? TopLevel(INamedTypeSymbol? type)
    {
        while (type?.ContainingType is not null) { type = type.ContainingType; }
        return type;
    }

    private static bool IsApi(INamedTypeSymbol type) => type.DeclaredAccessibility == Accessibility.Public;
}
