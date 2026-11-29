using System.Xml.Linq;
using Xunit;

namespace Kiji.RepositoryTests;

public sealed class SolutionTests
{
    private const string PackedByKiji = "src/Kiji.Runtime/Kiji.Runtime.csproj";

    [Fact]
    public void SolutionListsEveryProject()
    {
        var listed = XDocument.Parse(RepositoryFiles.ReadText("Kiji.slnx")).Descendants("Project")
            .Select(project => (string)project.Attribute("Path")!)
            .ToHashSet(StringComparer.Ordinal);
        var projects = RepositoryFiles.List("*.csproj")
            .Where(path => !path.StartsWith("tests/Kiji.PackageTests/Fixture/", StringComparison.Ordinal) && path != PackedByKiji)
            .ToHashSet(StringComparer.Ordinal);

        Assert.True(listed.SetEquals(projects),
            $"Kiji.slnx must list every project except {PackedByKiji}, which only Kiji's pack builds, since CI builds the solution. Missing: "
            + string.Join(", ", projects.Except(listed)) + ". Not found: " + string.Join(", ", listed.Except(projects)) + ".");
    }
}
