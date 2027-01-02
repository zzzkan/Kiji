using System.Text;
using Kiji.Incremental;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace Kiji.Markdown;

internal static class MarkdownSourceReader
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

    private static readonly Encoding[] EncodingsWithByteOrderMark =
    [
        Utf8,
        new UTF32Encoding(bigEndian: false, byteOrderMark: true, throwOnInvalidCharacters: true),
        new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true),
        new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
        new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
    ];

    internal static MarkdownSource<TFrontMatter> Read<TFrontMatter>(
        FileInfo file,
        IDeserializer deserializer)
    {
        var bytes = File.ReadAllBytes(file.FullName);
        var contentHash = BuildFingerprint.HashBytes(bytes);
        string content;
        try
        {
            content = DecodeText(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw new InvalidOperationException(
                $"Markdown file '{file.FullName}' cannot be decoded. Save it as UTF-8. {exception.Message}", exception);
        }

        (TFrontMatter FrontMatter, string Body) parsed;
        string frontMatterText;
        try
        {
            parsed = MarkdownFrontMatterParser.ParseContentAndBody<TFrontMatter>(content, deserializer, out frontMatterText);
        }
        catch (Exception exception)
        {
            var position = exception is YamlException { Start: { Index: > 0 } start } ? $" at line {start.Line}" : string.Empty;
            throw new InvalidOperationException(
                $"Failed to parse YAML front matter of '{file.FullName}'{position}. {exception.Message}",
                exception);
        }

        return new MarkdownSource<TFrontMatter>(
            parsed.FrontMatter,
            parsed.Body,
            contentHash,
            BuildFingerprint.HashText(frontMatterText));
    }

    internal static string DecodeText(byte[] bytes)
    {
        var encoding = Array.Find(EncodingsWithByteOrderMark, encoding => bytes.AsSpan().StartsWith(encoding.Preamble));
        return encoding is null ? Utf8.GetString(bytes) : encoding.GetString(bytes.AsSpan(encoding.Preamble.Length));
    }
}
