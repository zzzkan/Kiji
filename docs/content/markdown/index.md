---
title: Markdown and images
description: Load Markdown with YAML front matter and publish responsive local images.
order: 40
section: Guides
---

Kiji loads Markdown files into a typed collection that pages list and render, and
publishes the images beside them as responsive images.

## Register Markdown content

Markdown files can start with YAML front matter, whose fields you define in a class:

```csharp
public sealed class FrontMatter
{
    public string? Title { get; set; }
    public string? Description { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public List<string> Tags { get; set; } = [];
}
```

```markdown
---
title: Hello, Kiji
description: The first post on the site.
publishedAt: 2026-01-01
tags: [dotnet, kiji]
---

This is a Markdown-backed page.
```

```csharp
builder.AddMarkdownContent<FrontMatter>();
```

This registers `ContentCollection<MarkdownContent<FrontMatter>>`. It creates no pages by
itself; map items to pages with `AddPageParameters<TPage>` as in
[Getting started](../getting-started/#add-a-markdown-page).

Keys are camel case, such as `publishedAt` for `PublishedAt`, and match case-insensitively.
Unknown keys, repeated keys, malformed YAML, and values that do not fit your class fail the
build. Dates must start with a complete `yyyy-MM-dd` date and can add a time and offset;
dates without an offset are read as UTC. A `DateOnly` property accepts only `yyyy-MM-dd`.

To make a key mandatory, declare its property with the C# `required` modifier. The build
fails when a file leaves the key out, or leaves its value empty, as in `title:`. An empty
value is allowed when the property is nullable. An empty number reads as `0` and an empty
`bool` as `false`. A property without `required` keeps your class's default when the key is
missing.

Front matter must start on the first line and end with a `---` line; otherwise the build
fails. A file without front matter gets your class's default values, so it fails when the
class has a `required` property.

## Choose the files

By default, Kiji loads `*.md` files recursively from `content/`. Set `Directory` to use
another directory, absolute or relative to the project, and `FileFilter` to skip files:

```csharp
builder.AddMarkdownContent<FrontMatter>(options =>
{
    options.Directory = "content/posts";
    options.FileFilter = file => !file.Name.StartsWith('_');
});
```

Save the files as UTF-8. The build also reads UTF-16 and UTF-32 files that start with a byte
order mark, and fails on a file it cannot decode, such as one saved as Latin-1 or Shift_JIS.

The directory may be a symbolic link itself. The build fails when a directory or a
Markdown file below it is a symbolic link or junction, instead of following it.

Kiji keeps `content/` out of the SDK's default items, so it needs no project settings.
Files there are never compiled, whatever `Directory` is set to; keep Razor components
and C# files outside it.

For another directory inside the project, such as `articles/`, add this to your project
file to keep builds and `dotnet watch` from slowing down as content grows:

```xml
<PropertyGroup>
  <DefaultItemExcludes>$(DefaultItemExcludes);articles/**</DefaultItemExcludes>
</PropertyGroup>
```

## Use a site-specific model

To give pages a model with a slug, project each file. Keep the content itself and read
front matter through it. The projection can also validate values:

```csharp
public sealed record Post(string Slug, MarkdownContent<FrontMatter> Content);
```

```csharp
builder.AddMarkdownContent<FrontMatter, Post>(content => new Post(
    Slug: Path.GetFileName(Path.GetDirectoryName(content.Id))!,
    Content: content));
```

This registers `ContentCollection<Post>` instead. The projection sees one file at a time,
so compute collection-wide results, such as tag counts, while rendering. Return a new,
read-only instance for each file, as this record is; see
[page dependencies](../incremental-builds/#page-dependencies).

## Register several collections of the same type

Use a service key for sources such as translations or documentation versions:

```csharp
builder.AddKeyedMarkdownContent<FrontMatter>("en", options => options.Directory = "content/en");
builder.AddKeyedMarkdownContent<FrontMatter>("ja", options => options.Directory = "content/ja");
var english = services.GetRequiredKeyedService<ContentCollection<MarkdownContent<FrontMatter>>>("en");
```

Each item's `Id` is still its path relative to its own directory.

## Render a Markdown body

Pass a collection item through `AddPageParameters` and use `MarkdownBody`:

```razor
<div class="prose"><MarkdownBody Content="@Post" /></div>

@code {
    [Parameter] public MarkdownContent<FrontMatter> Post { get; set; } = default!;
}
```

With the `Post` model, use `Content="@Post.Content"`. You can also call `RenderAsync()`
and render the result as a `MarkupString`. Both produce raw HTML, so render only trusted
Markdown or sanitize it first. Render the body on each page that shows it instead of
copying HTML rendered for another page.

## Customize parsing and HTML

`MarkdownOptions` applies to every source. Defaults include GFM-style tables, task lists,
autolinks and strikethrough, footnotes, GitHub heading IDs, and `{.class}` attributes.
Other Markdig extensions, such as math and diagrams, are opt-in:

```csharp
using Markdig;
using Markdig.Extensions.AutoIdentifiers;
using Microsoft.Extensions.DependencyInjection;
using YamlDotNet.Serialization.NamingConventions;

builder.Services.Configure<MarkdownOptions>(options =>
{
    options.Pipeline.UseEmojiAndSmiley();
    options.Pipeline.Extensions.Replace<AutoIdentifierExtension>(new AutoIdentifierExtension(AutoIdentifierOptions.Default));
    options.Yaml.WithNamingConvention(UnderscoredNamingConvention.Instance);
});
```

`Use*` leaves an extension that is already registered unchanged, so use
`Extensions.Replace` to change its settings. To transform the parsed document, attach
`options.Pipeline.DocumentProcessed`. To discard unknown front matter keys, call
`options.Yaml.IgnoreUnmatchedProperties()`.

## Links and deployment paths

Browsers resolve a relative link from the page's URL, not from the Markdown file. Link to
another page by its URL, such as `../second-post/` for `/posts/second-post/`, not by its
`.md` file. Put files to download, such as PDFs, in `wwwroot/`: from `/posts/first-post/`,
`../../files/paper.pdf` leads to `wwwroot/files/paper.pdf`.

The publish fails and names the Markdown file when a relative link or image with a file
extension, such as `paper.pdf`, `diagram.svg`, or `../second-post/index.md`, leads to a file
that the site does not publish. Letter case must match. The development server does not run
this check, and Kiji never checks links without a
file extension, links starting with `/`, links in HTML, or links that leave the site. If your
site rewrites `.md` links, do it in `options.Pipeline.DocumentProcessed`, which runs before
the check.

Kiji does not add the base path to links starting with `/`, so prefer
document-relative links when the site is published under a
[subpath](../deployment/#publish-under-a-subpath).

## Local images

Place an image beside a Markdown file and reference it with a relative URL:

```text
content/
└── hello-kiji/
    ├── index.md
    └── photo.jpg
```

```markdown
![A description](photo.jpg)
```

For `.jpg`, `.jpeg`, `.png`, `.gif`, and `.webp` files, Kiji writes WebP versions under
the site's `_images/` directory: 320, 640, 960, and 1280 pixels wide when the source is wider,
plus one at the source width, up to 1920 pixels. The `<img>` gets a `srcset` and the source
dimensions, and every image after the first loads lazily. To change the widths or the
quality, see [`ImageProcessorOptions`](../api-images/#imageprocessoroptions).

Attributes such as `![Photo](photo.jpg){width=300 loading=eager}` replace the ones Kiji
generates. When only `width` or `height` is a positive integer, Kiji computes the other from
the source aspect ratio: for a 1920×1080 source, `width=300` gives `height="169"`.

The output is static: animated images keep only their first frame, metadata such as EXIF
is removed, and colors are converted to sRGB. Kiji applies the EXIF orientation first, so
portrait phone photos stay upright. WebP holds at most 16383 pixels per side, so the largest
version of a very long image, such as a full-page screenshot, is narrower than its source.

Kiji does not publish images in other formats, such as SVG and AVIF, from a content directory.
Put them, and any image to keep as is, in `wwwroot/` and
[link to them there](#links-and-deployment-paths). Remote images, paths starting with `/`, and `<img>` written
in HTML are left unchanged.

### Share an image between articles

Relative image paths are resolved from the Markdown file, including `../` paths:

```text
content/
├── shared/
│   └── photo.jpg
├── first/
│   └── index.md
└── second/
    └── index.md
```

Both articles can use:

```markdown
![A description](../shared/photo.jpg)
```

Kiji writes the variants once under `_images/`, with file names derived from the source
bytes and the processing settings. Articles that reference the same image share its files
and URLs whatever their routes, and images with the same name but different content stay
separate. The URLs include the site's [subpath](../deployment/#publish-under-a-subpath).

Editing an image rerenders every page that uses it. A publish restores missing variants
and removes a variant once no page references it.

The image must be inside a content directory registered with `AddMarkdownContent`, such
as the default `content/`. A content directory may be outside the project or be a symbolic
link itself; pages that read files outside the project are rendered on every publish. The
render fails when the image is missing, when the path leaves the content directories, or
when it passes through a symbolic link or junction below one.

During development, unchanged images are not encoded again after a reload.

To replace the image processor, see [`IImageProcessor`](../api-images/#iimageprocessor).
