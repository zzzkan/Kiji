using Kiji.Diagnostics;
using Kiji.Paths;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;

namespace Kiji.Rendering;

internal sealed partial class StaticErrorBoundaryLogger(ILogger<ErrorBoundary> logger, ResolvedSitePaths? paths = null) : IErrorBoundaryLogger
{
    public ValueTask LogErrorAsync(Exception exception)
    {
        ExceptionCaught(logger, exception.Message, exception);
        if (paths?.CaughtExceptionsPath is { } path && logger.IsEnabled(LogLevel.Warning))
        {
            PublishReport.AddCaughtException(path, PageRenderContext.Current?.RoutePath ?? "Outside a page", exception);
        }
        return ValueTask.CompletedTask;
    }

    [LoggerMessage(100, LogLevel.Warning, "Unhandled exception rendering component: {Message}")]
    private static partial void ExceptionCaught(ILogger logger, string message, Exception exception);
}
