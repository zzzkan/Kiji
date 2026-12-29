using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.AspNetCore.Components;

namespace Kiji.Routing;

internal static class PageDiscovery
{
    private static readonly ConcurrentDictionary<Assembly, IReadOnlyList<DiscoveredPage>> AssemblyCache = new();
    private static readonly ConcurrentDictionary<Type, Dictionary<string, ComponentParameter>> ParameterCache = new();
    private static readonly ConcurrentDictionary<Type, IReadOnlyList<DiscoveredPage>> TypeCache = new();

    internal sealed record DiscoveredPage(Type ComponentType, StaticPageDefinition PageDefinition)
    {
        internal string SourceIdentifier => PageDefinition.SourceIdentifier;
    }

    public static IReadOnlyList<DiscoveredPage> FromAssembly(Assembly assembly)
    {
        return AssemblyCache.GetOrAdd(assembly, static assembly => ScanAssembly(assembly));
    }

    internal static Dictionary<string, ComponentParameter> Parameters(Type componentType)
    {
        return ParameterCache.GetOrAdd(
            componentType,
            static type => type
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(static property => property.IsDefined(typeof(ParameterAttribute), inherit: true))
                .ToDictionary(
                    static property => property.Name,
                    static property => new ComponentParameter(property.PropertyType,
                        property.SetMethod is { IsPublic: true } && property.GetIndexParameters().Length == 0),
                    StringComparer.OrdinalIgnoreCase));
    }

    internal static void ClearCache()
    {
        AssemblyCache.Clear();
        ParameterCache.Clear();
        TypeCache.Clear();
    }

    private static IReadOnlyList<DiscoveredPage> ScanAssembly(Assembly assembly)
    {
        return [.. assembly.ExportedTypes.Where(IsPageComponent).SelectMany(DeclaredPages)];
    }

    internal static IReadOnlyList<DiscoveredPage> FromType(Type pageType)
    {
        if (!IsPageComponent(pageType))
        {
            throw new InvalidOperationException(
                $"Type '{pageType.FullName}' is not a routable Razor component. Only non-abstract classes implementing '{nameof(IComponent)}' can be pages.");
        }

        return TypeCache.GetOrAdd(pageType, static type => EnsureUniqueRoutes([.. DeclaredPages(type)]));
    }

    internal static IReadOnlyList<DiscoveredPage> EnsureUniqueRoutes(IReadOnlyList<DiscoveredPage> pages)
    {
        var routes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in pages)
        {
            if (!routes.Add(page.SourceIdentifier))
            {
                throw new InvalidOperationException($"Multiple components declare the route template '{page.SourceIdentifier}'.");
            }
        }
        return pages;
    }

    private static bool IsPageComponent(Type type)
    {
        return type is { IsClass: true, IsAbstract: false } && typeof(IComponent).IsAssignableFrom(type);
    }

    private static IEnumerable<DiscoveredPage> DeclaredPages(Type type)
    {
        return type.GetCustomAttributes<RouteAttribute>(inherit: false)
            .Select(attribute => new DiscoveredPage(type, StaticPageDefinition.Create(attribute.Template)));
    }
}
