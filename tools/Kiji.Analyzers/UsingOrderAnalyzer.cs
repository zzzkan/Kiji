using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Kiji.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UsingOrderAnalyzer : DiagnosticAnalyzer
{
    public static readonly DiagnosticDescriptor Rule = new(
        id: "KR0013",
        title: "Using directives are sorted",
        messageFormat: "'{0}' belongs before '{1}'. Order using directives as global, then System namespaces, other namespaces by name segment, using static, then aliases.",
        category: "Repository",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "Names compare one dot-separated segment at a time, so Kiji.Images comes before Kiji.Images.Skia and Kiji.Incremental.");

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxTreeAction(AnalyzeTree);
    }

    private static void AnalyzeTree(SyntaxTreeAnalysisContext context)
    {
        foreach (var node in context.Tree.GetRoot(context.CancellationToken).DescendantNodesAndSelf(static node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax))
        {
            var usings = node switch
            {
                CompilationUnitSyntax unit => unit.Usings,
                BaseNamespaceDeclarationSyntax ns => ns.Usings,
                _ => default,
            };
            for (var index = 1; index < usings.Count; index++)
            {
                if (Compare(usings[index - 1], usings[index]) > 0)
                {
                    context.ReportDiagnostic(Diagnostic.Create(Rule, usings[index].GetLocation(), Text(usings[index]), Text(usings[index - 1])));
                }
            }
        }
    }

    private static int Compare(UsingDirectiveSyntax left, UsingDirectiveSyntax right)
    {
        var group = Group(left).CompareTo(Group(right));
        if (group != 0)
        {
            return group;
        }

        var leftSegments = Name(left).Split('.');
        var rightSegments = Name(right).Split('.');
        for (var index = 0; index < Math.Min(leftSegments.Length, rightSegments.Length); index++)
        {
            var segment = StringComparer.OrdinalIgnoreCase.Compare(leftSegments[index], rightSegments[index]);
            if (segment == 0)
            {
                segment = StringComparer.Ordinal.Compare(leftSegments[index], rightSegments[index]);
            }

            if (segment != 0)
            {
                return segment;
            }
        }

        return leftSegments.Length.CompareTo(rightSegments.Length);
    }

    private static int Group(UsingDirectiveSyntax directive)
    {
        var global = directive.GlobalKeyword.IsKind(SyntaxKind.None) ? 1 : 0;
        var kind = directive.Alias is not null ? 3 : directive.StaticKeyword.IsKind(SyntaxKind.None) ? 1 : 2;
        var name = Name(directive);
        var system = directive.Alias is null && (name == "System" || name.StartsWith("System.", StringComparison.Ordinal)) ? 0 : 1;
        return (global * 10 + kind) * 10 + system;
    }

    private static string Name(UsingDirectiveSyntax directive) =>
        directive.Alias?.Name.Identifier.ValueText ?? directive.NamespaceOrType.ToString();

    private static string Text(UsingDirectiveSyntax directive) => directive.WithoutTrivia().ToString();
}
