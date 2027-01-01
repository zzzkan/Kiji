using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using YamlDotNet.Serialization;

namespace Kiji.Markdown;

internal sealed class CachedPropertyTypeInspector(ITypeInspector inner) : ITypeInspector
{
    private readonly ConcurrentDictionary<(Type Type, string Name, bool IgnoreUnmatched, bool CaseInsensitive), CachedPropertyDescriptor?> _matches = new();
    private readonly ConditionalWeakTable<object, HashSet<string>> _writtenProperties = [];

    public IEnumerable<IPropertyDescriptor> GetProperties(Type type, object? container) => inner.GetProperties(type, container);

    public IPropertyDescriptor GetProperty(Type type, object? container, string name, bool ignoreUnmatched, bool caseInsensitivePropertyMatching)
    {
        if (container is not null)
        {
            return inner.GetProperty(type, container, name, ignoreUnmatched, caseInsensitivePropertyMatching);
        }

        var key = (type, name, ignoreUnmatched, caseInsensitivePropertyMatching);
        if (!_matches.TryGetValue(key, out var match))
        {
            var property = inner.GetProperty(type, null, name, ignoreUnmatched, caseInsensitivePropertyMatching);
            match = property is null ? null : new CachedPropertyDescriptor(property, _writtenProperties);
            match = _matches.GetOrAdd(key, match);
        }

        return match!;
    }

    public string GetEnumName(Type enumType, string name) => inner.GetEnumName(enumType, name);

    public string GetEnumValue(object enumValue) => inner.GetEnumValue(enumValue);

    public bool HasParseMethod(Type type) => inner.HasParseMethod(type);

    public object? Parse(string value, Type expectedType) => inner.Parse(value, expectedType);
}
