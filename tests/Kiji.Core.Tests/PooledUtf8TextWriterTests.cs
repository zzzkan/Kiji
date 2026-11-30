using System.Text;
using CsCheck;
using Kiji.Rendering;
using Xunit;

namespace Kiji.Core.Tests;

public sealed class PooledUtf8TextWriterTests : IDisposable
{
    private static readonly string[] Overloads = ["char", "string", "span", "array"];
    private readonly string _testDir;

    public PooledUtf8TextWriterTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), $"PooledUtf8TextWriterTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
        {
            Directory.Delete(_testDir, recursive: true);
        }
    }

    [Fact]
    public void WriteToFile_MixedWrites_ProducesExactUtf8WithoutBom()
    {
        var path = Path.Combine(_testDir, "output.html");
        using var writer = new PooledUtf8TextWriter();

        writer.Write("<!doctype html>");
        writer.Write('<');
        writer.Write("html>");
        writer.Write("日本語のテキストと絵文字 🦆 を含む".AsSpan());
        writer.Write(['<', '/', 'h', 't', 'm', 'l', '>'], 0, 7);
        writer.WriteToFile(path);

        var expected = "<!doctype html><html>日本語のテキストと絵文字 🦆 を含む</html>";
        var bytes = File.ReadAllBytes(path);
        Assert.False(bytes is [0xEF, 0xBB, 0xBF, ..], "Output must not start with a UTF-8 BOM.");
        Assert.Equal(expected, Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void Write_SurrogatePairSplitAcrossWrites_TranscodesCorrectly()
    {
        var path = Path.Combine(_testDir, "surrogate.txt");
        using var writer = new PooledUtf8TextWriter();

        var emoji = "🦆";
        writer.Write(emoji[0]);
        writer.Write(emoji[1]);
        writer.WriteToFile(path);

        Assert.Equal("🦆", File.ReadAllText(path));
    }

    [Fact]
    public void Write_TrailingUnpairedHighSurrogate_FlushesAsReplacementCharacter()
    {
        var path = Path.Combine(_testDir, "unpaired.txt");
        using var writer = new PooledUtf8TextWriter();

        writer.Write("ok");
        writer.Write('\uD83E');
        writer.WriteToFile(path);

        Assert.Equal("ok�", File.ReadAllText(path));
    }

    [Fact]
    public void Write_ContentLargerThanInitialCapacity_GrowsAndStaysExact()
    {
        var path = Path.Combine(_testDir, "large.html");
        using var writer = new PooledUtf8TextWriter(initialCapacity: 128);

        var chunk = "<p>0123456789 abcdefghijklmnopqrstuvwxyz 日本語テキスト</p>\n";
        var expected = new StringBuilder();
        for (var i = 0; i < 2000; i++)
        {
            writer.Write(chunk);
            expected.Append(chunk);
        }

        writer.WriteToFile(path);

        Assert.Equal(expected.ToString(), File.ReadAllText(path));
    }

    [Fact]
    public void Write_AnyTextSplitAcrossOverloads_MatchesUtf8Encoding()
    {
        var utf16 = Gen.Frequency(
            (4, Gen.Char['a', 'z']),
            (2, Gen.Char['\u0080', '\uD7FF']),
            (3, Gen.Char['\uD800', '\uDBFF']),
            (3, Gen.Char['\uDC00', '\uDFFF']),
            (1, Gen.Char['\uE000', '\uFFFF']));
        var writes = Gen.Select(Gen.Int[0, 3], utf16.Array[0, 6]).Array[0, 12];

        writes.Sample(
            chunks =>
            {
                using var writer = new PooledUtf8TextWriter(initialCapacity: 4);
                foreach (var (overload, chars) in chunks)
                {
                    switch (overload)
                    {
                        case 0:
                            foreach (var value in chars)
                            {
                                writer.Write(value);
                            }
                            break;
                        case 1:
                            writer.Write(new string(chars));
                            break;
                        case 2:
                            writer.Write(chars.AsSpan());
                            break;
                        default:
                            writer.Write(chars, 0, chars.Length);
                            break;
                    }
                }

                var text = string.Concat(chunks.Select(static chunk => new string(chunk.Item2)));
                Assert.Equal(
                    Convert.ToHexString(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text)),
                    Convert.ToHexString(writer.ToArray()));
            },
            iter: 10_000,
            print: static chunks => string.Join(" | ", chunks.Select(static chunk =>
                $"{Overloads[chunk.Item1]}:{string.Concat(chunk.Item2.Select(static value => $"\\u{(int)value:X4}"))}")));
    }
}
