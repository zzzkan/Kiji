using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Kiji.Hosting;

internal static class LiveReloadScript
{
    private const string ScriptPath = "/_kiji/livereload.js";

    private static readonly Lazy<string> Source = new(static () =>
    {
        using var stream = typeof(LiveReloadScript).Assembly.GetManifestResourceStream("Kiji.Hosting.livereload.js")
            ?? throw new InvalidOperationException("Embedded live reload script not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    });

    internal static void Map(WebApplication web, LiveReloadHub hub)
    {
        web.Map("/_kiji/reload", async context =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            string? origin = context.Request.Headers.Origin;
            if (!string.IsNullOrEmpty(origin)
                && !string.Equals(origin, $"{context.Request.Scheme}://{context.Request.Host}", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            using var stopping = web.Lifetime.ApplicationStopping.Register(context.Abort);
            await hub.HandleClientAsync(context.WebSockets.AcceptWebSocketAsync, context.RequestAborted);
        });

        web.MapGet(ScriptPath, static async context =>
        {
            context.Response.ContentType = "text/javascript; charset=utf-8";
            context.Response.Headers.CacheControl = "no-store";
            await context.Response.WriteAsync(Source.Value, context.RequestAborted);
        });
    }

    internal static string Inject(string html, PathString pathBase)
    {
        var scriptPath = HtmlEncoder.Default.Encode(pathBase.ToUriComponent() + ScriptPath);
        var tag = $"""<script src="{scriptPath}" defer></script>""";
        var bodyCloseIndex = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return bodyCloseIndex >= 0
            ? html.Insert(bodyCloseIndex, tag)
            : html + tag;
    }
}
