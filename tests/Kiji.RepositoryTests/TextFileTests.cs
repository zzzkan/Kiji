using System.Text;
using Xunit;

namespace Kiji.RepositoryTests;

public sealed class TextFileTests
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    [Fact]
    public void TextFilesEndWithANewlineAndHaveNoTrailingWhitespace()
    {
        var failures = new List<string>();
        foreach (var path in RepositoryFiles.List("."))
        {
            var bytes = File.ReadAllBytes(Path.Combine(RepositoryFiles.Root, path));
            if (bytes.Length == 0 || Array.IndexOf(bytes, (byte)0) >= 0 || !IsUtf8(bytes))
            {
                continue;
            }

            if (bytes[^1] != (byte)'\n')
            {
                failures.Add($"{path}: no newline at the end");
            }

            var lines = Utf8.GetString(bytes).Split('\n');
            var trailing = Array.FindIndex(lines, line => line.TrimEnd('\r').Length != line.TrimEnd('\r').TrimEnd(' ', '\t').Length);
            if (trailing >= 0)
            {
                failures.Add($"{path}:{trailing + 1}: trailing whitespace");
            }
        }

        Assert.True(failures.Count == 0,
            ".editorconfig requires every file to end with a newline and no line to end with spaces or tabs. Fix:"
            + Environment.NewLine + string.Join(Environment.NewLine, failures));
    }

    private static bool IsUtf8(byte[] bytes)
    {
        try
        {
            Utf8.GetCharCount(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}
