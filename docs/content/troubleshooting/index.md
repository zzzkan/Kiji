---
title: Troubleshooting and FAQ
description: Fix common setup, development server, and deployment problems.
order: 70
section: Help
---

## Setup and build

### NU1202 or NETSDK1045 mentions .NET 10

Kiji needs the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) or later
and a project targeting `net10.0` or later. Check `dotnet --version` and
`<TargetFramework>`.

### You must install or update .NET to run this application

The site cannot run on any installed .NET version. Install the version that the message
names, or a later one. If a later major version is already installed, update the Kiji
package, because Kiji 0.11.0 and earlier do not use it. Then check that the project,
`runtimeconfig.template.json`, and `DOTNET_ROLL_FORWARD` do not limit the version; see
[Which .NET versions are supported?](#which-net-versions-are-supported).

### KIJI1003: Kiji sites require Microsoft.NET.Sdk.Razor

Change the first line of the project file to `<Project Sdk="Microsoft.NET.Sdk.Razor">`.

### KIJI1001: Kiji cannot generate the site

The project's assembly does not exist, usually because publishing skipped the build with
`--no-build`. Build first, or publish without that option.

### KIJI1002: The site exited without completing a publish

`Program.cs` finished without running the site, so the output directory may still hold an
earlier publish. End `Program.cs` with `await builder.Build().RunAsync();`. If it already does,
check that it waits for `RunAsync` and does not catch its exceptions.

When the message says that Kiji generated no files, the site ran but has nothing to publish:
add a page.

### KIJI1007: Kiji sites build for the current runtime

Add `<UseCurrentRuntimeIdentifier>true</UseCurrentRuntimeIdentifier>` to the project's
`<PropertyGroup>`, as in [Create the project](../getting-started/#create-the-project), or set
a `RuntimeIdentifier`. Kiji restores the image library and precompiled code for that runtime
only.

### KIJI1008: The site uses SkiaSharp

The site references SkiaSharp, the image library Kiji uses, so Kiji uses the site's version
instead of its own. Reference at least the version the message names. A newer version also
needs its native library for the site's runtime: on Linux, reference
`SkiaSharp.NativeAssets.Linux.NoDependencies` at the same version. On Windows and macOS,
SkiaSharp brings it.

## Development server

### The development server returns 404 for every page

`BaseUrl` has a path, so the site is served under it, for example at
<http://localhost:8080/my-site/>. See [Publish under a subpath](../deployment/#publish-under-a-subpath).

### Failed to bind to address: address already in use

Port 8080 is taken. Run `dotnet watch -- --urls http://127.0.0.1:5000` to use another.

### Changes to Program.cs have no effect

`dotnet watch` applies them only after a restart, as its `ENC0118` warning says. Press
`Ctrl+R` in its terminal.

### feed.xml or sitemap.xml returns 404 while developing

Only `dotnet publish` writes feeds, sitemaps, and other generated files. See
[Generated files](../recipes/#generated-files).

## Pages and content

### No parameter sets were registered

A route such as `/posts/{Slug}/` needs its values from `AddPageParameters<TPage>`. See
[Parameterized routes](../routing/#parameterized-routes).

### A page component requires authorization

The page has `[Authorize]`, but anyone can read a published page. Leave the page out, or add
`[AllowAnonymous]`. See
[Pages that require authorization](../routing/#pages-that-require-authorization).

### A page cannot be rendered

An exception stopped the page. The message names the page's address and component, such as
`Page '/reports/summer/' ('MySite.Pages.Report')`, so you can tell which of a component's pages
failed. The exception after `--->` is the cause.

### A page loses its stylesheet or head tags

The page has a second `HeadContent`, which replaces the shared one. See
[Layouts and the document head](../concepts/#layouts-and-the-document-head).

### Failed to parse YAML front matter

The message names the file and, when known, the line. The front matter has a key your class
does not define, the same key twice, no value for a `required` property, a value of the
wrong type, or malformed YAML. See
[Register Markdown content](../markdown/#register-markdown-content).

### Markdown file cannot be decoded

The file is saved in another encoding, such as Latin-1 or Shift_JIS. Save it as UTF-8 in
your editor.

### The site publishes no such file

A relative link or image in a Markdown file leads to a file that the site does not publish,
such as a PDF or an SVG beside the Markdown file, or another post's `.md` file. See
[Links and deployment paths](../markdown/#links-and-deployment-paths).

### An image cannot be processed

The image is damaged, or its content is in a format that Kiji cannot read. The message names
the image and the Markdown file that uses it. See [Local images](../markdown/#local-images).

### Contents directory not found

The directory given to `AddMarkdownContent`, `content/` by default, must exist. See
[Choose the files](../markdown/#choose-the-files).

### A button or @onclick handler does nothing

The output has no Blazor runtime, so event handlers never run. Use JavaScript; see
[Static output](../concepts/#static-output).

## Publishing and deployment

### Links or images break under a subpath

URLs that start with `/` skip the base path. Use `Site.ResolveUrl` and `Assets` in Razor,
and relative links in Markdown. See [Publish under a subpath](../deployment/#publish-under-a-subpath).

### KIJI1004: Set SiteInfo.BaseUrl to host a Kiji site under a path prefix

Remove `StaticWebAssetBasePath` from the site's project file and put the path in
`BaseUrl` instead. See [Publish under a subpath](../deployment/#publish-under-a-subpath).

### KIJI1006: ServiceWorker is outside the project directory or has no PublishedContent

Keep the worker inside the project, normally under `wwwroot/`, and set `PublishedContent`
to the worker to publish. See [Service worker](../deployment/#service-worker).

### A published page shows outdated external data

Kiji reuses a page unless something it tracks has changed, and it does not track files,
HTTP, or the clock. Mark the component with `[AlwaysRender]`; see
[Render pages that use external data](../incremental-builds/#render-pages-that-use-external-data).

### KIJI1009: The site exited while publishing

The lines below the message name the exception that stopped the publish, and the page if
[a page failed](#a-page-cannot-be-rendered). When there are none, the site stopped before
Kiji could report it, for example because `Program.cs` threw before
`StaticSite.CreateBuilder`. For the reason or a stack trace, run
`dotnet publish -o dist -v d`.

### KIJI1010: Error boundaries caught exceptions

The warning lists the exceptions that an `ErrorBoundary` caught. Each one starts with its
page, or with `Outside a page`, for example for a component that `AddArtifact` renders. The
publish succeeds, and the output contains the boundary's `ErrorContent`, or an empty element
without one. If you intend that, hide the warning as described in
[Logging](../api-kiji/#logging).

### dotnet publish prints no summary

In a terminal, Kiji's summary and other log messages appear only with
`dotnet publish -o dist -v d`. See [Logging](../api-kiji/#logging).

## Frequently asked questions

### Does the published site need .NET?

No. The output is HTML, CSS, images, and the files in `wwwroot/`. .NET is needed only to
build the site.

### Do I need Node.js?

No. Building a site needs only the .NET SDK.

### Which .NET versions are supported?

The .NET 10 SDK or later, with a project targeting `net10.0` or later.

A site runs on the major .NET version it targets. Only when that version is not installed
does it run on the next installed major version, so a `net10.0` site also works with only
the .NET 11 SDK. Publishing on another .NET version renders every page again. To allow only the major
version that the site targets, add this to the project's `<PropertyGroup>`:

```xml
<RollForward>Minor</RollForward>
```

If `runtimeconfig.template.json` sets `rollForward`, `rollForwardOnNoCandidateFx`,
`applyPatches`, or `frameworks` at its top level, Kiji uses that setting instead of its
default.

### Can I use Razor class libraries?

Yes. Their components render like your own, and their static assets are served under
`_content/{PackageId}/`. Pages in a library need `AddPageAssembly`; see
[Fixed routes](../routing/#fixed-routes). Components that rely on event handlers or
JavaScript interop do not become interactive; see [Blazor APIs](../api-blazor/).

### How do I add interactivity?

With JavaScript in `wwwroot/`, loaded through `Assets`. See
[Static assets](../concepts/#static-assets).

### Is there built-in search?

No. Generate a JSON index with `AddArtifact` and search it with a script; see
[JSON index of posts](../recipes/#json-index-of-posts).

### Where do I report a bug or ask for a feature?

See [Contributing](../contributing/).
