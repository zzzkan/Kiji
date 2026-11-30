namespace Kiji.Incremental;

internal static class CachePublicationTrace
{
    internal static readonly AsyncLocal<Action<CachePublicationStep, string?>?> Observer = new();

    internal static void Record(CachePublicationStep step, string? bundle = null) => Observer.Value?.Invoke(step, bundle);
}
