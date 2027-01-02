using System.Text;
using Xunit;
using YamlDotNet.Core;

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

    [Theory]
    [InlineData("---\ntitle: Post\ntags: [a]\n\n# Note\nlayout: post\n---\nBody", 6)]
    [InlineData("---  \r\ntitle: Post\r\ntags: [a]\r\nlayout: post\r\n---\r\nBody", 4)]
    [InlineData("---\ntags: [a]\ntitle: Post\nTitle: Again\ncount: 1\n---\nBody", 4)]
    [InlineData("---\ntags: [a]\ntitle:\ncount: 1\n---\nBody", 3)]
    [InlineData("---\ntitle: Post\ncount: many\ntags: [a]\n---\nBody", 3)]
    [InlineData("---\ntitle: Post\ntags: a: b\n---\nBody", 3)]
    [InlineData("---\n%YAML 1.2\n--- # metadata\ntitle: Post\nlayout: post\n---\nBody", 5)]
    public void Read_InvalidFrontMatter_FailsNamingTheLineInTheFile(string content, int line)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Read<Post>(Encoding.UTF8.GetBytes(content)));
        Assert.Contains($"'{Path.Combine(_directory, "post.md")}' at line {line}.", error.Message, StringComparison.Ordinal);
        Assert.Equal(line, Assert.IsAssignableFrom<YamlException>(error.InnerException).Start.Line);
    }

    [Theory]
    [InlineData("Body")]
    [InlineData("---\ntitle: Post\nauthor: {}\n---\nBody")]
    public void Read_FailureWithoutAPosition_NamesNoLine(string content)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Read<Post>(Encoding.UTF8.GetBytes(content)));
        Assert.Contains($"'{Path.Combine(_directory, "post.md")}'. Missing", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("---\n%YAML 1.2\n--- # metadata\ntitle: Post\n---\nBody")]
    [InlineData("---\r\n--- {title: Post}\r\n---\r\nBody")]
    public void Read_FrontMatterWithItsOwnDocumentMarker_IsRead(string content)
    {
        var source = Read<Post>(Encoding.UTF8.GetBytes(content));
        Assert.Equal("Post", source.FrontMatter.Title);
        Assert.Equal("Body", source.Body);
    }

    private string ReadBody(byte[] bytes) => Read<Dictionary<string, string>>(bytes).Body;

    private MarkdownSource<T> Read<T>(byte[] bytes)
    {
        var file = new FileInfo(Path.Combine(_directory, "post.md"));
        File.WriteAllBytes(file.FullName, bytes);
        return MarkdownSourceReader.Read<T>(file, new MarkdownOptions().CreateDeserializer());
    }

    private sealed class Post
    {
        public required string Title { get; init; }

        public string[] Tags { get; init; } = [];

        public int Count { get; init; }

        public Writer? Author { get; init; }
    }

    private sealed class Writer
    {
        public required string Name { get; init; }
    }
}
