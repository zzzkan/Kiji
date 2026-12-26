using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Kiji.Tests.TestSite.TypedParameters;

[Route("/fixed-parameters/")]
public sealed class FixedParameterPage : ComponentBase
{
    [Inject] public ContentRenderLog Log { get; set; } = default!;
    [Parameter] public string Title { get; set; } = "Default title";
    [Parameter] public int Count { get; set; } = 7;
    [Parameter, EditorRequired] public string? Description { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        Log.Record(Title);
        builder.AddContent(0, FormattableString.Invariant($"{Title}|{Count}|{Description}"));
    }
}
