namespace Kiji.Routing;

internal sealed record StaticPageDefinition
{
    public StaticPageDefinition(
        string sourceIdentifier,
        IReadOnlyList<PageSegment> segments,
        string? routePathOverride = null,
        string? outputRelativePathOverride = null)
    {
        SourceIdentifier = sourceIdentifier;
        Segments = segments;
        RoutePathOverride = routePathOverride;
        OutputRelativePathOverride = outputRelativePathOverride;

        ValidateConfiguration();
    }

    public string SourceIdentifier { get; }

    public IReadOnlyList<PageSegment> Segments { get; }

    public string? RoutePathOverride { get; }

    public string? OutputRelativePathOverride { get; }

    public bool IsDynamic => Segments.Any(static segment => segment is PageParameterSegment);

    public IReadOnlyList<string> ParameterNames =>
        [.. Segments
            .OfType<PageParameterSegment>()
            .Select(static segment => segment.Name)];

    public static StaticPageDefinition Create(
        string routeTemplate,
        string? routePathOverride = null,
        string? outputRelativePathOverride = null)
    {
        var normalizedTemplate = NormalizeRouteTemplate(routeTemplate);

        return new StaticPageDefinition(
            normalizedTemplate,
            ParseSegments(normalizedTemplate),
            routePathOverride,
            outputRelativePathOverride);
    }

    private static string NormalizeRouteTemplate(string routeTemplate)
    {
        if (string.IsNullOrWhiteSpace(routeTemplate))
        {
            throw new InvalidOperationException("Route template cannot be empty.");
        }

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

    public (string RoutePath, string OutputRelativePath) BindPath(IReadOnlyDictionary<string, string>? parameters = null)
    {
        if (RoutePathOverride is not null && OutputRelativePathOverride is not null)
        {
            return (RoutePathOverride, OutputRelativePathOverride);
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
                    output[i] = GetParameterValue(parameter.Name, parameters);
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

        if (fileName.Contains('\\', StringComparison.Ordinal) || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw CreateUnsupportedRouteTemplateException(routeTemplate, segment, "characters that cannot appear in a file name");
        }
        return new PageLiteralSegment(segment, fileName);
    }

    private static bool IsSupportedParameterName(string parameterName)
    {
        if (string.IsNullOrWhiteSpace(parameterName))
        {
            return false;
        }

        if (!IsSupportedParameterNameStart(parameterName[0]))
        {
            return false;
        }

        return parameterName[1..].All(IsSupportedParameterNamePart);
    }

    private static bool IsSupportedParameterNameStart(char value)
    {
        return char.IsLetter(value) || value == '_';
    }

    private static bool IsSupportedParameterNamePart(char value)
    {
        return char.IsLetterOrDigit(value) || value == '_';
    }

    private static InvalidOperationException CreateUnsupportedRouteTemplateException(
        string routeTemplate,
        string segment,
        string reason)
    {
        return new InvalidOperationException(
            $"Route template '{routeTemplate}' uses unsupported {reason} in segment '{segment}'. Static generation supports only literal segments and simple route parameters like '{{Slug}}'.");
    }

    private void ValidateConfiguration()
    {
        var hasPathOverrides = RoutePathOverride is not null || OutputRelativePathOverride is not null;
        if (RoutePathOverride is null != OutputRelativePathOverride is null)
        {
            throw new InvalidOperationException(
                $"Route template '{SourceIdentifier}' must specify route and output overrides together.");
        }

        if (IsDynamic && hasPathOverrides)
        {
            throw new InvalidOperationException(
                $"Dynamic route template '{SourceIdentifier}' cannot override its resolved route or output path.");
        }
    }

    private static string GetParameterValue(string name, IReadOnlyDictionary<string, string>? parameters)
    {
        if (parameters is null || !parameters.TryGetValue(name, out var value))
        {
            throw new InvalidOperationException($"Route value '{name}' was not provided.");
        }

        return value;
    }

    internal abstract record PageSegment;

    internal sealed record PageLiteralSegment(string UrlSegment, string FileName) : PageSegment;

    internal sealed record PageParameterSegment(string Name) : PageSegment;
}
