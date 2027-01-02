using Kiji.Incremental;

namespace Kiji.Routing;

internal sealed record StaticPageDefinition(string SourceIdentifier, IReadOnlyList<StaticPageDefinition.PageSegment> Segments)
{
    internal const string NotFoundOutputPath = "404.html";
    internal const string NotFoundRoutePath = "/" + NotFoundOutputPath;

    internal static StaticPageDefinition NotFound { get; } =
        new(NotFoundRoutePath + "/", []) { FixedPath = (NotFoundRoutePath, NotFoundOutputPath) };

    public bool IsDynamic => Segments.Any(static segment => segment is PageParameterSegment);

    public IReadOnlyList<string> ParameterNames =>
        [.. Segments
            .OfType<PageParameterSegment>()
            .Select(static segment => segment.Name)];

    private (string RoutePath, string OutputRelativePath)? FixedPath { get; init; }

    public static StaticPageDefinition Create(string routeTemplate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(routeTemplate);

        var normalizedTemplate = NormalizeRouteTemplate(routeTemplate);
        return new StaticPageDefinition(normalizedTemplate, ParseSegments(normalizedTemplate));
    }

    private static string NormalizeRouteTemplate(string routeTemplate)
    {
        var normalized = routeTemplate.Trim();
        if (!normalized.StartsWith('/'))
        {
            normalized = '/' + normalized;
        }

        if (normalized.Length > 1 && !normalized.EndsWith('/'))
        {
            normalized += '/';
        }

        return normalized;
    }

    public (string RoutePath, string OutputRelativePath) BindPath(IReadOnlyDictionary<string, string> parameters)
    {
        if (FixedPath is { } path)
        {
            return path;
        }

        var output = new string[Segments.Count + 1];
        var route = new string[Segments.Count];
        for (var i = 0; i < Segments.Count; i++)
        {
            switch (Segments[i])
            {
                case PageLiteralSegment literal:
                    output[i] = literal.FileName;
                    route[i] = literal.UrlSegment;
                    break;
                case PageParameterSegment parameter:
                    output[i] = parameters[parameter.Name];
                    route[i] = Uri.EscapeDataString(output[i]);
                    break;
            }
        }
        output[^1] = "index.html";
        return (route.Length == 0 ? "/" : '/' + string.Join('/', route) + '/', Path.Combine(output));
    }

    private static IReadOnlyList<PageSegment> ParseSegments(string routeTemplate)
    {
        if (string.Equals(routeTemplate, "/", StringComparison.Ordinal))
        {
            return [];
        }

        return [.. routeTemplate
            .Trim('/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(segment => ParseSegment(routeTemplate, segment))];
    }

    private static PageSegment ParseSegment(string routeTemplate, string segment)
    {
        if (segment.Length > 2 && segment[0] == '{' && segment[^1] == '}')
        {
            var token = segment[1..^1];
            if (token.StartsWith('*'))
            {
                throw CreateUnsupportedRouteTemplateException(routeTemplate, segment, "catch-all parameters");
            }

            if (token.Contains(':', StringComparison.Ordinal))
            {
                throw CreateUnsupportedRouteTemplateException(routeTemplate, segment, "route constraints");
            }

            if (token.EndsWith('?'))
            {
                throw CreateUnsupportedRouteTemplateException(routeTemplate, segment, "optional parameters");
            }

            if (!IsSupportedParameterName(token))
            {
                throw CreateUnsupportedRouteTemplateException(routeTemplate, segment, "parameter syntax");
            }

            return new PageParameterSegment(token);
        }

        if (segment.Contains('{', StringComparison.Ordinal) || segment.Contains('}', StringComparison.Ordinal))
        {
            throw CreateUnsupportedRouteTemplateException(routeTemplate, segment, "composite segment syntax");
        }

        var fileName = Uri.UnescapeDataString(segment);
        if (fileName.Trim() is "." or "..")
        {
            throw CreateUnsupportedRouteTemplateException(routeTemplate, segment, "dot segments");
        }

        if (fileName.Contains('\\', StringComparison.Ordinal) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !BuildManifest.IsRelativeOutput(fileName))
        {
            throw CreateUnsupportedRouteTemplateException(routeTemplate, segment, "characters that cannot appear in a file name");
        }
        return new PageLiteralSegment(segment, fileName);
    }

    private static bool IsSupportedParameterName(string parameterName)
    {
        return !char.IsDigit(parameterName[0]) && parameterName.All(static c => char.IsLetterOrDigit(c) || c == '_');
    }

    private static InvalidOperationException CreateUnsupportedRouteTemplateException(
        string routeTemplate,
        string segment,
        string reason)
    {
        return new InvalidOperationException(
            $"Route template '{routeTemplate}' uses unsupported {reason} in segment '{segment}'. Static generation supports only literal segments and simple route parameters like '{{Slug}}'.");
    }

    internal abstract record PageSegment;

    internal sealed record PageLiteralSegment(string UrlSegment, string FileName) : PageSegment;

    internal sealed record PageParameterSegment(string Name) : PageSegment;
}
