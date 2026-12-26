using Kiji.Definition;
using Kiji.Generation;
using Kiji.Routing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kiji.Hosting;

internal sealed class SiteSnapshotFactory(IServiceProvider services, StaticSiteOptions options)
{
    private readonly PageParameterRegistration[] _pageParameters = [.. services.GetServices<PageParameterRegistration>()];

    internal SiteSnapshot Create()
    {
        var snapshotPhases = new BuildPhaseTimer();
        var scanned = new List<PageDiscovery.DiscoveredPage>();
        foreach (var assembly in options.PageAssemblies)
        {
            scanned.AddRange(PageDiscovery.FromAssembly(assembly));
        }

        var parameterRoutes = _pageParameters.Select(static registration => registration.ComponentType)
            .Distinct().ToDictionary(static type => type, FindParameterRoutes);
        var scannedTypes = scanned.Select(static page => page.ComponentType).ToHashSet();
        scanned.AddRange(parameterRoutes.Keys.Where(type => !scannedTypes.Contains(type)).SelectMany(PageDiscovery.FromType));

        var discovered = PageDiscovery.EnsureUniqueRoutes(ApplyNotFoundOverride(scanned));

        snapshotPhases.Mark(BuildPhaseTimer.Discovery);

        var pageParameters = new Dictionary<string, List<IReadOnlyDictionary<string, object?>>>(StringComparer.OrdinalIgnoreCase);
        foreach (var registration in _pageParameters)
        {
            var routes = parameterRoutes[registration.ComponentType];
            IReadOnlyList<IReadOnlyDictionary<string, object?>> entries =
                [.. registration.Parameters(services).Select(ConvertParameters)];
            snapshotPhases.Mark(BuildPhaseTimer.RouteEntries);
            ValidateRouteEntries(registration.ComponentType, routes, entries);
            snapshotPhases.Mark(BuildPhaseTimer.RouteValidation);

            foreach (var route in routes)
            {
                if (!pageParameters.TryGetValue(route.SourceIdentifier, out var combined))
                {
                    pageParameters.Add(route.SourceIdentifier, combined = []);
                }
                combined.AddRange(entries);
            }
        }

        snapshotPhases.Mark(BuildPhaseTimer.Routes);

        var plannedPages = StaticPagePlanner.PlanPages(discovered, pageParameters);

        snapshotPhases.Mark(BuildPhaseTimer.Planning);

        return new SiteSnapshot(plannedPages);
    }

    private IReadOnlyList<PageDiscovery.DiscoveredPage> FindParameterRoutes(Type componentType)
    {
        ValidatePageAssembly(componentType);
        var pages = PageDiscovery.FromType(componentType);
        if (pages.Count == 0)
        {
            throw new InvalidOperationException(
                $"Page component '{componentType.FullName}' does not declare a '@page' route template.");
        }
        var parameterized = pages.Where(static page => page.PageDefinition.IsDynamic).ToArray();
        return parameterized.Length > 0 ? parameterized : pages;
    }

    private void ValidatePageAssembly(Type componentType)
    {
        if (!options.PageAssemblies.Contains(componentType.Assembly))
        {
            throw new InvalidOperationException(
                $"Page component '{componentType.FullName}' belongs to an unregistered assembly. Call AddPageAssembly(typeof({componentType.Name}).Assembly) before building the site.");
        }
    }

    private static void ValidateRouteEntries(
        Type componentType,
        IReadOnlyList<PageDiscovery.DiscoveredPage> routes,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> entries)
    {
        var declaredParameters = PageDiscovery.Parameters(componentType);
        var routeList = string.Join(", ", routes.Select(static route => $"'{route.SourceIdentifier}'"));

        foreach (var entry in entries)
        {
            foreach (var route in routes)
            {
                var missing = route.PageDefinition.ParameterNames
                    .Where(name => !entry.ContainsKey(name))
                    .OrderBy(static name => name, StringComparer.Ordinal)
                    .ToArray();
                if (missing.Length > 0)
                {
                    throw new InvalidOperationException(
                        $"Page parameters for '{componentType.FullName}' did not supply required route values for '{route.SourceIdentifier}': {string.Join(", ", missing.Select(static name => $"'{name}'"))}.");
                }
            }

            foreach (var (name, value) in entry)
            {
                if (!declaredParameters.TryGetValue(name, out var property))
                {
                    throw new InvalidOperationException(
                        $"Page parameters for '{componentType.FullName}' ({routeList}) supplied '{name}', which is not a declared '[Parameter]' property.");
                }
                if (!property.IsWritable)
                {
                    throw new InvalidOperationException(
                        $"Page parameters for '{componentType.FullName}' ({routeList}) supplied parameter '{name}', which must have a public setter and cannot be an indexer.");
                }
                var type = property.PropertyType;
                var compatible = value is null
                    ? !type.IsValueType || Nullable.GetUnderlyingType(type) is not null
                    : type.IsInstanceOfType(value);
                if (!compatible)
                {
                    throw new InvalidOperationException(
                        $"Page parameters for '{componentType.FullName}' ({routeList}) supplied parameter '{name}': expected '{type.FullName}', actual '{value?.GetType().FullName ?? "null"}'. Implicit parameter conversions are not supported.");
                }
            }
        }
    }

    private IReadOnlyList<PageDiscovery.DiscoveredPage> ApplyNotFoundOverride(
        IReadOnlyList<PageDiscovery.DiscoveredPage> discovered)
    {
        if (options.NotFoundComponentType is not { } notFoundComponentType)
        {
            return discovered;
        }

        ValidatePageAssembly(notFoundComponentType);
        var candidates = PageDiscovery.FromType(notFoundComponentType);
        if (candidates.Count > 1)
        {
            throw new InvalidOperationException(
                $"Not-found component '{notFoundComponentType.FullName}' can declare at most one '@page' route template.");
        }

        return [.. discovered.Where(page => page.ComponentType != notFoundComponentType),
            new PageDiscovery.DiscoveredPage(notFoundComponentType, StaticPageDefinition.NotFound)];
    }

    private static IReadOnlyDictionary<string, object?> ConvertParameters(object values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return new RouteValueDictionary(values)
            .ToDictionary(static pair => pair.Key, static pair => pair.Value, StringComparer.OrdinalIgnoreCase);
    }
}
