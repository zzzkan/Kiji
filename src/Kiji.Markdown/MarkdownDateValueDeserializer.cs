using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.Utilities;

namespace Kiji.Markdown;

internal sealed class MarkdownDateValueDeserializer(IValueDeserializer inner) : IValueDeserializer
{
    private static readonly TagName s_stringTag = new("tag:yaml.org,2002:str");

    public object? DeserializeValue(IParser parser, Type expectedType, SerializerState state, IValueDeserializer nestedObjectDeserializer)
    {
        if (MarkdownDateTimeConverter.IsDate(expectedType))
        {
            if (parser.Accept<AnchorAlias>(out var alias))
            {
                var value = inner.DeserializeValue(parser, expectedType, state, nestedObjectDeserializer);
                if (value is not (null or string)) { return value; }
                parser = new ScalarParser(Untagged(AnchorName.Empty, (string?)value ?? string.Empty, ScalarStyle.Plain, alias));
            }
            else if (parser.Accept<Scalar>(out var scalar) && scalar.Tag == s_stringTag)
            {
                parser.MoveNext();
                parser = new ScalarParser(Untagged(scalar.Anchor, scalar.Value, scalar.Style, scalar));
            }
        }
        return inner.DeserializeValue(parser, expectedType, state, nestedObjectDeserializer);
    }

    private static Scalar Untagged(AnchorName anchor, string text, ScalarStyle style, ParsingEvent source) =>
        new(anchor, TagName.Empty, text, style, isPlainImplicit: true, isQuotedImplicit: true, source.Start, source.End);

    private sealed class ScalarParser(Scalar scalar) : IParser
    {
        public ParsingEvent? Current { get; private set; } = scalar;

        public bool MoveNext()
        {
            Current = null;
            return false;
        }
    }
}
