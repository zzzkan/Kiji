using System.Text;
using Xunit;

namespace Kiji.Markdown.Tests;

public sealed class MarkdownSourceReaderTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("kiji-markdown-source-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void Read_DecodesUtf8AndEncodingsWithAByteOrderMark()
    {
        const string body = "日本語 🐦 \uFFFD\r\n\uFEFF";
        Encoding[] encodings = [new UTF8Encoding(false), new UTF8Encoding(true),
            Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32, new UTF32Encoding(true, true)];
        foreach (var encoding in encodings)
        {
            Assert.Equal(body, ReadBody([.. encoding.GetPreamble(), .. encoding.GetBytes(body)]));
        }
    }

    [Theory]
    [InlineData(new byte[] { (byte)'c', (byte)'a', (byte)'f', 0xE9, (byte)'\n' })]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, 0xFF })]
    [InlineData(new byte[] { 0xE2, 0x82 })]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x00, 0xD8 })]
    [InlineData(new byte[] { 0xFE, 0xFF, 0x00 })]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x00, 0x00, 0x00, 0x00, 0x11, 0x00 })]
    public void Read_UndecodableBytes_FailsNamingTheFile(byte[] bytes)
    {
        var error = Assert.Throws<InvalidOperationException>(() => ReadBody(bytes));
        Assert.Contains(Path.Combine(_directory, "post.md"), error.Message, StringComparison.Ordinal);
    }

    private string ReadBody(byte[] bytes)
    {
        var file = new FileInfo(Path.Combine(_directory, "post.md"));
        File.WriteAllBytes(file.FullName, bytes);
        return MarkdownSourceReader.Read<Dictionary<string, string>>(file, new MarkdownOptions().CreateDeserializer()).Body;
    }
}
