using Kiji.Incremental;
using Kiji.Rendering;
using Microsoft.AspNetCore.Authorization;

namespace Kiji.Routing;

internal static class StaticPagePlanner
{
    public static IReadOnlyList<PageRenderRequest> PlanPages(
        IReadOnlyList<PageDiscovery.DiscoveredPage> pages,
        IReadOnlyDictionary<string, List<IReadOnlyDictionary<string, object?>>> parametersByPage)
    {
        var plannedPages = new List<PageRenderRequest>();
        foreach (var page in pages.OrderBy(static page => page.SourceIdentifier, StringComparer.OrdinalIgnoreCase))
        {
            if (!parametersByPage.TryGetValue(page.SourceIdentifier, out var parameterSets))
            {
                if (page.PageDefinition.IsDynamic)
                {
                    throw new InvalidOperationException(
                        $"Page component '{page.ComponentType.FullName}' has route '{page.SourceIdentifier}' requiring route values ({string.Join(", ", page.PageDefinition.ParameterNames)}), but no parameter sets were registered. Call AddPageParameters<{page.ComponentType.Name}>; return an empty sequence to generate no pages.");
                }
                parameterSets = [new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)];
            }
            if (parameterSets.Count > 0 && RequiresAuthorization(page.ComponentType))
            {
                throw new InvalidOperationException(
                    $"Page component '{page.ComponentType.FullName}' ('{page.SourceIdentifier}') requires authorization, but anyone can read a published page. To leave it out, {HowToLeaveOut(page, pages)}. To publish it for everyone, add [AllowAnonymous].");
            }
            plannedPages.AddRange(CreatePages(page, parameterSets));
        }

        plannedPages.Sort(static (left, right) => StringComparer.OrdinalIgnoreCase.Compare(
            left.OutputRelativePath, right.OutputRelativePath));
        ValidateUniqueOutputPaths(plannedPages);
        return plannedPages;
    }

    private static bool RequiresAuthorization(Type componentType)
    {
        var attributes = componentType.GetCustomAttributes(inherit: true);
        return attributes.Any(static attribute => attribute is IAuthorizeData or IAuthorizationRequirementData)
            && !attributes.Any(static attribute => attribute is IAllowAnonymous);
    }

    private static string HowToLeaveOut(PageDiscovery.DiscoveredPage page, IReadOnlyList<PageDiscovery.DiscoveredPage> pages)
    {
        if (page.PageDefinition == StaticPageDefinition.NotFound)
        {
            return "remove or replace its UseNotFoundPage registration";
        }
        var receivesParameters = page.PageDefinition.IsDynamic
            || !pages.Any(other => other.ComponentType == page.ComponentType && other.PageDefinition.IsDynamic);
        return receivesParameters
            ? $"return an empty sequence from AddPageParameters<{page.ComponentType.Name}>"
            : "delete this route's '@page' directive";
    }

    private static IEnumerable<PageRenderRequest> CreatePages(
        PageDiscovery.DiscoveredPage page,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> parameterSets)
    {
        foreach (var parameters in parameterSets)
        {
            var routeValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var name in page.PageDefinition.ParameterNames)
            {
                var value = Convert.ToString(parameters[name], System.Globalization.CultureInfo.InvariantCulture);
                if (string.IsNullOrWhiteSpace(value))
                {
                    throw new InvalidOperationException(
                        $"Route value '{name}' on '{page.ComponentType.FullName}' ('{page.SourceIdentifier}') resolved to null or whitespace.");
                }
                if (value.Contains('/', StringComparison.Ordinal) || value.Contains('\\', StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Page parameters for '{page.ComponentType.FullName}' supplied invalid route value '{name}' for '{page.SourceIdentifier}': '{value}'. Route values must be a single route segment and cannot contain '/' or '\\'.");
                }
                if (value.Trim() is "." or "..")
                {
                    throw new InvalidOperationException(
                        $"Page parameters for '{page.ComponentType.FullName}' supplied invalid route value '{name}' for '{page.SourceIdentifier}': '{value}'. Route values cannot be '.' or '..'.");
                }
                if (!BuildManifest.IsRelativeOutput(value))
                {
                    throw new InvalidOperationException(
                        $"Page parameters for '{page.ComponentType.FullName}' supplied invalid route value '{name}' for '{page.SourceIdentifier}': '{value}'. Route values cannot contain ':' or null characters, because they name output directories.");
                }
                routeValues.Add(name, value);
            }
            var (routePath, outputRelativePath) = page.PageDefinition.BindPath(routeValues);
            yield return new PageRenderRequest(
                page.SourceIdentifier,
                page.ComponentType,
                parameters,
                routePath,
                outputRelativePath);
        }
    }

    private static void ValidateUniqueOutputPaths(IReadOnlyList<PageRenderRequest> pages)
    {
        var duplicateOutputPath = pages
            .GroupBy(static page => page.OutputRelativePath, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(static group => group.Count() > 1);

        if (duplicateOutputPath is not null)
        {
            var sources = string.Join(
                ", ",
                duplicateOutputPath.Select(static page => $"'{page.SourceIdentifier}'").Distinct(StringComparer.OrdinalIgnoreCase));

            throw new InvalidOperationException(
                $"Static generation produced duplicate output path '{duplicateOutputPath.Key}' from {sources}. Each page must resolve to a unique output path.");
        }

        var outputs = pages.Select(static page => page.OutputRelativePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var page in pages)
        {
            var directory = Path.GetDirectoryName(page.OutputRelativePath);
            while (!string.IsNullOrEmpty(directory))
            {
                if (outputs.Contains(directory))
                {
                    throw new InvalidOperationException(
                        $"Page output '{page.OutputRelativePath}' requires directory '{directory}', which is also a page output file.");
                }
                directory = Path.GetDirectoryName(directory);
            }
        }
    }
}
