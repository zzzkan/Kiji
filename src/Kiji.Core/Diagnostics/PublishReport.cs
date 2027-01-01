using System.Text;

namespace Kiji.Diagnostics;

internal static class PublishReport
{
    private static readonly Lock Gate = new();

    internal static void WriteFailureOnUnhandledException(string path) =>
        AppDomain.CurrentDomain.UnhandledException += (_, arguments) => Append(path, Describe((Exception)arguments.ExceptionObject));

    internal static void ClearFailure(string path)
    {
        if (File.Exists(path)) { File.Delete(path); }
    }

    internal static void AddCaughtException(string path, string source, Exception exception) =>
        Append(path, $"{source}: {Describe(exception)}\n");

    private static void Append(string path, string text)
    {
        try
        {
            lock (Gate) { File.AppendAllText(path, text); }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string Describe(Exception exception)
    {
        var description = new StringBuilder($"{exception.GetType()}: {exception.Message}");
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            description.Append($"\n ---> {inner.GetType()}: {inner.Message}");
        }
        return description.ToString();
    }
}
