using Kiji.Testing;
using Xunit;

namespace Kiji.Markdown.Tests;

public sealed class MarkdownFrontMatterParserTests
{
    private static (T FrontMatter, string Body) Parse<T>(string markdown) =>
        MarkdownFrontMatterParser.ParseContentAndBody<T>(markdown, new MarkdownOptions().CreateDeserializer());

    [Theory]
    [InlineData("---\ntitle: Test\n---\n# Body\n", "title: Test", "# Body\n")]
    [InlineData("---  \r\ntitle: Test\r\n---  \r\n\r\nBody\r\n", "title: Test", "Body\r\n")]
    [InlineData("---\ntitle: a---b\n----\nnote: text\n---\nIntro\n\n---\nOutro", "title: a---b\n----\nnote: text", "Intro\n\n---\nOutro")]
    [InlineData("---\n\n---\nBody", "", "Body")]
    [InlineData("---\n---\nBody", "", "Body")]
    [InlineData("---\r\n---\r\nBody", "", "Body")]
    [InlineData("---\n---", "", "")]
    [InlineData("# Body", null, null)]
    [InlineData("----\ntitle: Test\n---\nBody", null, null)]
    [InlineData("---title: Test\n---\nBody", null, null)]
    [InlineData("---\ntitle: Test\n---", "title: Test", "")]
    public void ExtractsDelimitedYamlAndPreservesBody(string content, string? expectedYaml, string? expectedBody)
    {
        var extracted = MarkdownFrontMatterParser.ExtractFrontMatter(content, out var yaml, out var body);
        Assert.Equal(expectedYaml is not null, extracted);
        if (extracted)
        {
            Assert.Equal(expectedYaml, content[yaml]);
            Assert.Equal(expectedBody, content[body]);
        }
    }

    [Fact]
    public void Parse_LeadingBlankLineInFrontMatter_Deserializes()
    {
        var (frontMatter, _) = Parse<FrontMatter>("---\n\ntitle: Blank Lead\ncreatedAt: 2024-01-15\n---\nBody\n");
        Assert.Equal("Blank Lead", frontMatter.Title);
    }

    [Theory]
    [InlineData("---")]
    [InlineData("---\ntitle: Hello")]
    [InlineData("---\r\ntitle: Hello\r\n----\r\nBody")]
    public void Parse_UnclosedFrontMatter_Fails(string markdown)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Parse<FrontMatter>(markdown));
        Assert.Contains("closing '---'", error.Message);
    }

    [Theory]
    [InlineData("\n---\ntitle: Hello\n---\nBody")]
    [InlineData(" \t\r\n\r\n---\r\ntitle: Hello")]
    public void Parse_FrontMatterAfterBlankLines_Fails(string markdown)
    {
        var error = Assert.Throws<InvalidOperationException>(() => Parse<FrontMatter>(markdown));
        Assert.Contains("first line", error.Message);
    }

    [Theory]
    [InlineData("    ---\n    Code block")]
    [InlineData("\n    ---\n    Code block")]
    [InlineData("\n# Heading\n\n---\nBody")]
    public void Parse_OrdinaryMarkdown_PreservesBody(string markdown)
    {
        var (frontMatter, body) = Parse<FrontMatter>(markdown);
        Assert.Null(frontMatter.Title);
        Assert.Equal(markdown, body);
    }

    [Theory]
    [InlineData("10:30")]
    [InlineData("January 15")]
    public void Parse_IncompleteDates_FailForBothDateTypes(string value)
    {
        var markdown = $"---\ndate: \"{value}\"\n---\n";
        Assert.Throws<YamlDotNet.Core.YamlException>(() => Parse<Dictionary<string, DateTimeOffset>>(markdown));
        Assert.Throws<YamlDotNet.Core.YamlException>(() => Parse<Dictionary<string, DateTime?>>(markdown));
    }

    [Theory]
    [InlineData("2/1/2026")]
    [InlineData("2026-1-2")]
    [InlineData("2026-01-02T10:00:00Z")]
    public void Parse_DateOnlyOtherThanAnIsoDate_Fails(string value)
    {
        Assert.Throws<YamlDotNet.Core.YamlException>(() => Parse<Dictionary<string, DateOnly>>($"---\ndate: {value}\n---\n"));
    }

    [Theory]
    [InlineData("day: !!str VALUE")]
    [InlineData("optionalDay: !!str VALUE")]
    [InlineData("offset: !!str VALUE")]
    [InlineData("dateTime: !!str VALUE")]
    [InlineData("title: &d VALUE\nday: *d")]
    [InlineData("title: &d VALUE\noptionalDay: *d")]
    [InlineData("title: &d VALUE\noffset: *d")]
    [InlineData("title: &d VALUE\noptionalOffset: *d")]
    [InlineData("title: &d VALUE\ndateTime: *d")]
    public void Parse_DateThatYamlReadsAsAStringFirst_FollowsTheSameRules(string yaml)
    {
        var (read, _) = Parse<DatedFrontMatter>($"---\n{yaml.Replace("VALUE", "2026-01-02", StringComparison.Ordinal)}\n---\n");
        Assert.Contains(new DateOnly(2026, 1, 2), new DateOnly?[] { read.Day, read.OptionalDay, DateOnly.FromDateTime(read.Offset.UtcDateTime),
            read.OptionalOffset is { } offset ? DateOnly.FromDateTime(offset.UtcDateTime) : null, DateOnly.FromDateTime(read.DateTime) });
        Assert.Throws<YamlDotNet.Core.YamlException>(() =>
            Parse<DatedFrontMatter>($"---\n{yaml.Replace("VALUE", "2/1/2026", StringComparison.Ordinal)}\n---\n"));
    }

    [Fact]
    public void Parse_NoDate_StaysNoDateThroughAnAlias()
    {
        Assert.Null(Parse<DatedFrontMatter>("---\ntitle: &d\noptionalDay: *d\n---\n").FrontMatter.OptionalDay);
        Assert.Throws<YamlDotNet.Core.YamlException>(() => Parse<DatedFrontMatter>("---\ntitle: &d\nday: *d\n---\n"));
    }

    [Theory]
    [InlineData("optionalDay: 'null'")]
    [InlineData("optionalDay: !!str null")]
    [InlineData("title: &d 'null'\noptionalDay: *d")]
    [InlineData("title: &d '~'\noptionalDay: *d")]
    [InlineData("title: &d ''\noptionalDay: *d")]
    public void Parse_TextThatLooksLikeNull_IsNotAMissingDate(string yaml)
    {
        Assert.Throws<YamlDotNet.Core.YamlException>(() => Parse<DatedFrontMatter>($"---\n{yaml}\n---\n"));
    }

    private sealed class DatedFrontMatter
    {
        public string? Title { get; init; }
        public DateOnly Day { get; init; }
        public DateOnly? OptionalDay { get; init; }
        public DateTimeOffset Offset { get; init; }
        public DateTimeOffset? OptionalOffset { get; init; }
        public DateTime DateTime { get; init; }
    }

    [Fact]
    public void Parse_DateOnly_ReadsAnIsoDate()
    {
        var (dates, _) = Parse<Dictionary<string, DateOnly?>>("---\ndate: 2026-01-02\nempty:\n---\n");
        Assert.Equal(new DateOnly(2026, 1, 2), dates["date"]);
        Assert.Null(dates["empty"]);
    }

    [Fact]
    public void Parse_RequestedFrontMatterType_ParsesYaml()
    {
        var (frontMatter, body) = Parse<FrontMatter>(
            """
            ---
            title: Test Post
            description: A sample post
            createdAt: 2024-01-15
            tags:
              - test
              - sample
            ---

            Body.
            """);

        Assert.Equal("Test Post", frontMatter.Title);
        Assert.Equal("A sample post", frontMatter.Description);
        Assert.True(frontMatter.CreatedAt.HasValue);
        Assert.Equal(new DateTime(2024, 1, 15), frontMatter.CreatedAt.Value.DateTime);
        Assert.Equal(["test", "sample"], frontMatter.Tags);
        Assert.Equal("Body.", body);
    }

    [Theory]
    [InlineData("# Body")]
    [InlineData("---\n# draft\n---\n# Body")]
    public void Parse_OptionalFrontMatter_UsesModelDefaults(string markdown)
    {
        var (frontMatter, body) = Parse<FrontMatter>(markdown);
        Assert.Null(frontMatter.Title);
        Assert.Equal("# Body", body);
    }

    [Fact]
    public void Parse_KeyCasingIsAcceptedAndUnknownKeysFail()
    {
        var (frontMatter, _) = Parse<FrontMatter>("---\nTitle: Post\nTags: [a, b]\n---\nBody");
        Assert.Equal("Post", frontMatter.Title);
        Assert.Equal(["a", "b"], frontMatter.Tags);
        var error = Assert.Throws<YamlDotNet.Core.YamlException>(() => Parse<FrontMatter>("---\ncreated_at: 2024-01-15\n---\nBody"));
        Assert.Contains("created_at", error.Message);
    }

    [Theory]
    [InlineData("title: First\ntitle: Second")]
    [InlineData("title: First\nTitle: Second")]
    public void Parse_RepeatedKey_Fails(string yaml)
    {
        var error = Assert.Throws<YamlDotNet.Core.YamlException>(() => Parse<FrontMatter>($"---\n{yaml}\n---\nBody"));
        Assert.Contains("title", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_KeysThatRepeatOnlyInSeparateMappings_AreAccepted()
    {
        var (items, _) = Parse<Dictionary<string, FrontMatter>>("---\npost:\n  title: First\nPost:\n  title: Second\n---\nBody");
        Assert.Equal(["First", "Second"], items.Values.Select(static item => item.Title));
    }

    [Theory]
    [InlineData("Body")]
    [InlineData("---\ndate: 2026-01-02\n---\nBody")]
    [InlineData("---\nsummary:\ndate: 2026-01-02\n---\nBody")]
    [InlineData("---\nsummary: ~\ndate: 2026-01-02\n---\nBody")]
    [InlineData("---\nsummary: Text\n---\nBody")]
    [InlineData("---\nsummary: Text\ndate:\n---\nBody")]
    public void Parse_RequiredPropertyWithoutValue_Fails(string markdown)
    {
        Assert.Throws<YamlDotNet.Core.YamlException>(() => Parse<RequiredFrontMatter>(markdown));
    }

    [Theory]
    [InlineData("updated:\nnote:")]
    [InlineData("updated: ~\nnote: ~")]
    public void Parse_RequiredNullableProperty_AcceptsAnEmptyValue(string yaml)
    {
        var (frontMatter, _) = Parse<RequiredNullableFrontMatter>($"---\n{yaml}\n---\nBody");
        Assert.Null(frontMatter.Updated);
        Assert.Null(frontMatter.Note);
    }

    private sealed class RequiredFrontMatter
    {
        public required string Summary { get; init; }

        public required DateTimeOffset Date { get; init; }
    }

    private sealed class RequiredNullableFrontMatter
    {
        public required DateTimeOffset? Updated { get; init; }

        public required string? Note { get; init; }
    }

    [Fact]
    public void Parse_DatesWithoutOffsetsAreUtc()
    {
        var (offsets, _) = Parse<Dictionary<string, DateTimeOffset?>>("---\nlocal: 2024-01-15T12:30:00\nexplicit: 2024-01-15T12:30:00+09:00\nempty: null\n---\n");
        Assert.Equal(TimeSpan.Zero, offsets["local"]!.Value.Offset);
        Assert.Equal(TimeSpan.FromHours(9), offsets["explicit"]!.Value.Offset);
        Assert.Null(offsets["empty"]);
        var (dates, _) = Parse<Dictionary<string, DateTime>>("---\ndate: 2024-01-15\n---\n");
        Assert.Equal(DateTimeKind.Utc, dates["date"].Kind);
        Assert.Equal(new DateTime(2024, 1, 15), dates["date"]);
    }
}
