using Kiji.Routing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Kiji.Core.Tests;

public sealed class StaticPagePlannerTests
{
    [Theory]
    [InlineData("/blog/{slug:alpha}/", "route constraints")]
    [InlineData("/blog/{slug?}/", "optional parameters")]
    [InlineData("/blog/{*slug}/", "catch-all parameters")]
    [InlineData("/blog/archive-{slug}/", "composite segment")]
    [InlineData("/posts/..", "dot segments")]
    [InlineData("/./posts/", "dot segments")]
    [InlineData("/posts/../{slug}/", "dot segments")]
    [InlineData("/posts/%2E%2E", "dot segments")]
    [InlineData("/posts/.%2E/", "dot segments")]
    [InlineData("/posts/%2e./", "dot segments")]
    [InlineData("/posts/%2e/", "dot segments")]
    [InlineData("/posts/..  /", "dot segments")]
    [InlineData("/posts/  ./{slug}/", "dot segments")]
    [InlineData("/posts/%20%2e.%20/", "dot segments")]
    [InlineData("/posts/a%2Fb/", "file name")]
    [InlineData("/posts/a%5Cb/", "file name")]
    [InlineData("/posts/a%00b/", "file name")]
    [InlineData("/posts/a:b/", "file name")]
    [InlineData("/posts/a%3Ab/", "file name")]
    public void UnsupportedRouteSyntax_FailsWithTemplateAndReason(string template, string reason)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => StaticPageDefinition.Create(template));
        Assert.Contains(template, exception.Message, StringComparison.Ordinal);
        Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("v1.2", "v1.2")]
    [InlineData("v1%2E2", "v1.2")]
    [InlineData("%252E%252E", "%2E%2E")]
    [InlineData("summer%20sale", "summer sale")]
    public void BindPath_DecodesLiteralSegmentsOnceForTheFileSystem(string segment, string directory)
    {
        var template = $"/posts/{segment}/";

        var (routePath, outputRelativePath) = StaticPageDefinition.Create(template).BindPath(new Dictionary<string, string>());

        Assert.Equal(template, routePath);
        Assert.Equal(Path.Combine("posts", directory, "index.html"), outputRelativePath);
    }

    [Theory]
    [InlineData(null, "null or whitespace")]
    [InlineData("", "null or whitespace")]
    [InlineData("  ", "null or whitespace")]
    [InlineData("nested/value", "'nested/value'. Route values must be a single route segment")]
    [InlineData("..", "'..'. Route values cannot be '.' or '..'")]
    [InlineData("Re: hello", "'Re: hello'. Route values cannot contain ':'")]
    [InlineData("a\0b", "Route values cannot contain ':' or null characters")]
    public void PlanPages_InvalidRouteValue_FailsWithRouteAndReason(string? value, string reason)
    {
        var exception = PlanningError(new() { ["/items/{Value}/"] = [new Dictionary<string, object?> { ["Value"] = value }] });

        Assert.Contains("route value 'Value'", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PlanPages_ParameterizedRouteWithoutParameterSets_FailsWithTheRegistrationToAdd()
    {
        Assert.Contains("AddPageParameters<ItemPage>", PlanningError([]).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(typeof(AuthorizedPage))]
    [InlineData(typeof(InheritsAuthorizedPage))]
    [InlineData(typeof(RequirementPage))]
    public void PlanPages_PageRequiringAuthorization_FailsWithTheComponent(Type page)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => StaticPagePlanner.PlanPages(PageDiscovery.FromType(page), NoParameters()));

        Assert.Contains(page.FullName!, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PlanPages_PageAllowingAnonymous_IsPlanned()
    {
        var pages = StaticPagePlanner.PlanPages(PageDiscovery.FromType(typeof(AnonymousPage)), NoParameters());

        Assert.Equal("/admin/", Assert.Single(pages).RoutePath);
    }

    [Fact]
    public void PlanPages_ExcludedPageRequiringAuthorization_IsLeftOut()
    {
        var parameters = NoParameters();
        parameters.Add("/admin/", []);

        Assert.Empty(StaticPagePlanner.PlanPages(PageDiscovery.FromType(typeof(AuthorizedPage)), parameters));
    }

    [Fact]
    public void PlanPages_FixedRouteThatParametersCannotExclude_FailsWithTheDirectiveToDelete()
    {
        var parameters = NoParameters();
        parameters.Add("/members/{Value}/", []);

        var exception = Assert.Throws<InvalidOperationException>(
            () => StaticPagePlanner.PlanPages(PageDiscovery.FromType(typeof(AuthorizedMixedRoutes)), parameters));

        Assert.Contains("('/members/')", exception.Message, StringComparison.Ordinal);
        Assert.Contains("'@page' directive", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("AddPageParameters", exception.Message, StringComparison.Ordinal);
    }

    private static Dictionary<string, List<IReadOnlyDictionary<string, object?>>> NoParameters() => [];

    private static InvalidOperationException PlanningError(Dictionary<string, List<IReadOnlyDictionary<string, object?>>> parameters)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => StaticPagePlanner.PlanPages(PageDiscovery.FromType(typeof(ItemPage)), parameters));
        Assert.Contains(typeof(ItemPage).FullName!, exception.Message, StringComparison.Ordinal);
        Assert.Contains("/items/{Value}/", exception.Message, StringComparison.Ordinal);
        return exception;
    }

    [Route("/items/{Value}/")]
    private sealed class ItemPage : ComponentBase;

    [Route("/admin/"), Authorize]
    private class AuthorizedPage : ComponentBase;

    [Route("/admin/")]
    private sealed class InheritsAuthorizedPage : AuthorizedPage;

    [Route("/admin/"), AllowAnonymous]
    private sealed class AnonymousPage : AuthorizedPage;

    [Route("/members/"), Route("/members/{Value}/"), Authorize]
    private sealed class AuthorizedMixedRoutes : ComponentBase;

    [Route("/admin/"), Requirement]
    private sealed class RequirementPage : ComponentBase;

    [AttributeUsage(AttributeTargets.Class)]
    private sealed class RequirementAttribute : Attribute, IAuthorizationRequirementData
    {
        public IEnumerable<IAuthorizationRequirement> GetRequirements() => [];
    }
}
