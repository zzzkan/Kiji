---
title: Versions and upgrades
navTitle: Versions
description: What stays compatible in Kiji 1.x, which .NET and Kiji versions are supported, and how to upgrade from 0.11 to 1.0.
order: 75
section: Help
---

What this page lists as compatible stays the same in every 1.x version. A change that breaks it
waits for 2.0.

## What stays compatible

- **The public API:** every public type and member of the Kiji package. The types of other
  libraries are [not included](#what-can-change-in-any-release).
- **MSBuild properties and items** that this documentation describes, such as
  `KijiReadyToRunDependencies` and `CompressionEnabled`.
- **Error codes:** a code such as `KIJI1002` keeps its meaning. Its text can change.
- **The output layout:** the page `/about/` is written to `about/index.html` and the not-found
  page to `404.html`. Files in `wwwroot/`, feeds, sitemaps, and custom artifacts keep their
  paths.

A bug fix can still change the output of a site that depended on the bug, or stop a publish
that used to write a wrong site. The [release notes](https://github.com/zzzkan/kiji/releases)
name such changes.

## What can change in any release

- **The cache** in `.kiji/` and its format. The first publish after an update renders every
  page.
- **Addresses under `_images/`.** Refer to an image from Markdown instead of copying its
  published address.
- **MSBuild targets** of the Kiji package, and its properties and items that this
  documentation does not describe.
- **The types of Markdig and YamlDotNet** that
  [`MarkdownOptions`](../api-markdown/#markdownoptions) exposes. Its `Pipeline` and `Yaml`
  properties stay, but any release can move to a new major version of these libraries, for
  example for a security fix. Code that uses their types can then need a change.
- **Heading IDs** and other HTML that Markdig generates, when a new Markdig version changes
  them.

## Supported .NET versions

The .NET 10 and .NET 11 SDKs can both build a site that targets `net10.0`. A site that targets
`net11.0` needs the .NET 11 SDK.

| .NET version | Target framework | Supported until   |
| ------------ | ---------------- | ----------------- |
| .NET 11      | `net11.0`        | November 14, 2028 |
| .NET 10      | `net10.0`        | November 14, 2028 |

The dates are the ends of
[Microsoft's support](https://dotnet.microsoft.com/platform/support/policy/dotnet-core). For
the .NET version that a site runs on, see
[Which .NET versions are supported?](../troubleshooting/#which-net-versions-are-supported).

## Which Kiji versions get fixes

Only the latest 1.x version. Every fix, including a security fix, goes into the next 1.x
release and not into older ones, so update to the latest version to get it.

## Upgrade from 0.11 to 1.0

1.0 removes nothing from the public API of 0.11, but it changes some defaults and stops a
publish that would write a wrong site. Update the package, then publish:

```powershell
dotnet add package Kiji
dotnet publish -o dist
```

Two changes can alter pages without an error:
[footnotes and attributes](#turn-on-footnotes-and-attributes), and the
[culture](#set-the-culture). Check those first. Most of the others stop the publish with an
error that says what to fix. If you upgrade from a version before 0.11, also read the
[release notes](https://github.com/zzzkan/kiji/releases) of the versions between.

### Turn on footnotes and attributes

Footnotes such as `[^1]` and attributes such as `{.class}` or `{width=300}` in Markdown are
now off, so text in braces stays as written. If your Markdown uses them, turn them on in
`Program.cs`, or keep only the call you need:

```csharp
using Kiji.Markdown;
using Markdig;
using Microsoft.Extensions.DependencyInjection;

builder.Services.Configure<MarkdownOptions>(options =>
    options.Pipeline.UseFootnotes().UseGenericAttributes());
```

If you leave them off, a heading with braces gets a new ID. Update links to the old one.

### Set the culture

Dates, numbers, the order of sorted text, and `.resx` translations no longer follow the
language of the operating system. They use the invariant culture, such as `01/02/2026` for
January 2. To keep another format, order, or language,
[set the culture](../configuration/#culture).

### Correct front matter and encodings

These Markdown files now stop the build:

- A file that leaves out the key of a property that is `required` in C#. Add the key, or remove
  `required`.
- A file that has the key of a `required` property but no value, as in `title:`. Add the value,
  or make the property nullable. This does not find an empty number or `bool`: they read as `0`
  and `false`, so an empty `draft:` means `false`.
- A file with the same key twice, also in different letter case, such as `title` and `Title`.
- A file with a `DateOnly` value in another form than `yyyy-MM-dd`.
- A file that Kiji cannot decode, such as one saved as Latin-1. Save it as UTF-8.

See [Register Markdown content](../markdown/#register-markdown-content).

### Correct links to files

A relative link or image in Markdown with a file extension, such as `paper.pdf` or
`../second-post/index.md`, now stops the publish when the site does not publish that file. Link to a page by its URL, and move
other files to `wwwroot/`. See
[Links and deployment paths](../markdown/#links-and-deployment-paths).

### Correct sitemap and feed paths

- Remove each path in `excludedPaths` of `AddSitemap` that matches no page, or correct it.
  Remove `404.html` too, because a sitemap never contains it.
- Write the path of each feed item with the same letter case as its page.

### Remove pages that need a server

- A page with `[Authorize]` now stops the publish, because anyone can read a published page.
  [Leave it out or allow everyone](../routing/#pages-that-require-authorization).
- A page that calls `NavigationManager.NotFound()` while it renders does too. Pass only
  existing items to `AddPageParameters`.

### Wait for the site in Program.cs

End `Program.cs` with `await builder.Build().RunAsync();` and do not catch its exceptions.
Otherwise the publish now fails with `KIJI1002`. In 0.11 it could succeed and leave an older
site in place.

### Check the output directory

- Output from 0.10 and 0.11 can stay in place. 1.0 refuses a directory that 0.9 or earlier
  wrote. Publish to a new directory, and compare it with the old one before you delete that.
- Remove symbolic links and junctions at paths that the site writes and in `_images/`.
- If you change permissions of files in `dist/`, set them again after each publish. Publishing
  now replaces a changed file instead of writing into it.

### Update scripts and project settings

- A failed publish reports `KIJI1009` instead of `MSB3073`. Change scripts that search for the
  old code.
- Exceptions that an error boundary catches now give the warning
  [`KIJI1010`](../troubleshooting/#kiji1010-error-boundaries-caught-exceptions). The publish
  still succeeds.
- If you set `RollForward` to `Major` so that a site runs with only the .NET 11 SDK, you can
  remove it. That is now the default.
