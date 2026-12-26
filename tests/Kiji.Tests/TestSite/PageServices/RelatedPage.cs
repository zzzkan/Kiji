using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Kiji.Tests.TestSite.PageServices;

[Route("/service-related/{Slug}/")]
public sealed class RelatedPage : ComponentBase
{
    [Inject] public RelatedPosts Related { get; set; } = null!;
    [Parameter] public string Slug { get; set; } = string.Empty;
    [Parameter] public string ContentKey { get; set; } = string.Empty;

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenElement(0, "p");
        builder.AddContent(1, $"related:{string.Join(',', Related.GetSlugs(ContentKey))}");
        builder.CloseElement();
    }
}
