using System.Xml.Linq;
using Xunit;

namespace Kiji.RepositoryTests;

public sealed class PackageValidationTests
{
    private const string Project = "src/Kiji/Kiji.csproj";
    private const string Suppressions = "src/Kiji/CompatibilitySuppressions.xml";

    [Fact]
    public void PackValidatesThePublicApiAgainstTheBaseline()
    {
        var properties = XDocument.Parse(RepositoryFiles.ReadText(Project)).Descendants()
            .Where(element => element.Parent?.Name.LocalName == "PropertyGroup")
            .GroupBy(element => element.Name.LocalName)
            .ToDictionary(group => group.Key, group => group.Last().Value.Trim(), StringComparer.Ordinal);

        Assert.True(properties.GetValueOrDefault("EnablePackageValidation") == "true"
            && !string.IsNullOrEmpty(properties.GetValueOrDefault("PackageValidationBaselineVersion"))
            && properties.GetValueOrDefault("ApiCompatEnableRuleCannotChangeParameterName") == "true",
            $"{Project} must keep EnablePackageValidation, PackageValidationBaselineVersion and ApiCompatEnableRuleCannotChangeParameterName: pack is what fails a public API break. List an intentional break in {Suppressions} instead.");
        Assert.False(properties.GetValueOrDefault("NoWarn", "").Contains("CP", StringComparison.Ordinal)
            || properties.ContainsKey("ApiCompatGenerateSuppressionFile"),
            $"{Project} may not silence package validation. List each intentional break in {Suppressions} instead.");
    }

    [Fact]
    public void EverySuppressionHasATargetUnderAReason()
    {
        var failures = new List<string>();
        var reason = false;
        foreach (var node in XDocument.Parse(RepositoryFiles.ReadText(Suppressions)).Root!.Nodes())
        {
            if (node is XComment comment)
            {
                reason = comment.Value.Trim().Length > 0;
            }
            else if (node is XElement { Name.LocalName: "Suppression" } suppression)
            {
                var target = suppression.Element("Target")?.Value.Trim();
                if (string.IsNullOrEmpty(target) || !reason)
                {
                    failures.Add(target ?? $"{suppression.Element("DiagnosticId")?.Value} without a target");
                }
            }
        }

        Assert.True(failures.Count == 0,
            $"Each suppression in {Suppressions} needs a Target and must follow a comment that says why its break is intended; a regenerated file loses those comments:"
            + Environment.NewLine + string.Join(Environment.NewLine, failures));
    }
}
