---
title: Incremental builds
description: Reuse unchanged pages and control page rendering.
order: 60
section: Guides
---

The first `dotnet publish` renders every page. Later publishes reuse a page's HTML when
nothing it depends on has changed, and always produce a complete site.

On a case-sensitive filesystem, changing a route from `posts/First/` to `posts/first/`
removes the old page from the publish directory.

## What changes cause work?

| Change | Pages rendered again |
| --- | --- |
| A Markdown file changes | Pages that receive the item, look it up by ID, or render its body. Front matter changes also render pages that enumerate the collection. |
| A Markdown file is renamed, even if only the letter case changes | Pages that receive the item, look it up by ID, or enumerate the collection. |
| Content is added, removed, or reordered | Pages that enumerate the collection. Pages are added or removed. |
| Page parameters change | The affected pages. |
| A different component renders the same URL | That page, even when its parameters stay the same. |
| A local image changes | Pages that use it. |
| A static asset is added, removed, or changed | Every page that uses `Assets` or `ImportMap`. |
| A file or page that a [relative Markdown link with a file extension](../markdown/#links-and-deployment-paths) leads to is no longer published | Pages that contain the link. The publish fails. |
| Code, packages, `SiteInfo`, the environment name, or [configuration](../api-kiji/#configuration) changes | All pages. |
| A resource translation such as `Strings.ja.resx` changes, in the site or a library it uses | All pages. |
| A .NET runtime setting changes, such as `InvariantGlobalization` or a value in `runtimeconfig.template.json` | All pages. |
| The [culture](../configuration/#culture) of the site or the local time zone of the machine changes | All pages. |

Pages that contain an `AlwaysRender` component or an error boundary render on every
publish, so an error boundary in a shared layout affects every page that uses it. Feeds,
sitemaps, and custom artifacts are regenerated on every publish.

## Page dependencies

Pass collection items directly through `AddPageParameters`, including related items such
as the previous and next post:

```csharp
builder.AddPageParameters<PostPage>(services =>
{
    var posts = services.GetRequiredService<ContentCollection<Post>>().ToArray();
    return posts.Select((post, index) => new
    {
        post.Slug,
        Post = post,
        Previous = index > 0 ? posts[index - 1] : null,
        Next = index + 1 < posts.Length ? posts[index + 1] : null,
    });
});
```

Each page renders again when its post or a neighboring post changes. Values created in the
factory, such as arrays or record copies made with `with`, make the page render on every
publish; see the [reusable parameter types](../api-kiji/#page-parameters).

Kiji does not track values assigned to an item after loading, so a reused page can show
old values. For example, if the factory sets `post.Next`, adding a post between two others
leaves the first post's page linking to the wrong post. Pass related items as parameters,
as above.

## Render pages that use external data

Kiji tracks reads through `ContentCollection<T>`, but not files, HTTP, environment
variables, the clock, or service state. Mark components that render such values:

```razor
@attribute [AlwaysRender]

<p>@Environment.GetEnvironmentVariable("SITE_ANNOUNCEMENT")</p>
```

Every page that renders the component, including through a layout, is rendered on every
publish. If external state decides whether a child component appears, mark the parent.
`AlwaysRender` does not refresh data that a service has cached. While serving, restart
`dotnet watch` when external data changes.

## Reset and inspect

Run `dotnet clean` before publishing to rebuild the project, render every page, and
regenerate images from scratch. Clean removes the build output and `.kiji`, including the
publish and image caches. Clean the Release configuration to match the default used by
`dotnet publish` on .NET 10.

```powershell
dotnet clean -c Release
dotnet publish -o dist

# Show Kiji's summary in a terminal.
dotnet publish -o dist -v d
```

For a message per page, set `Kiji.Build` to `Debug` in the
[Logging](../api-kiji/#logging) section. Changing that section keeps the cache.

Publishing keeps two portable caches that CI can restore independently:

| Directory     | Contents                                              | Size for 1,000 pages |
| ------------- | ----------------------------------------------------- | -------------------- |
| `.kiji/cache` | Page HTML, image variants and the manifest            | about 3.7 MB, plus images |
| `.kiji/jit`   | A profile of the code a publish compiles, and a stamp naming the code it was recorded for | about 120 KB |

Most of a publish's time goes to compiling code. With the profile, a publish compiles
the recorded methods in the background before pages need them, even when every page
renders. The profile never changes output, and an outdated profile only does less. A
publish records a new one when the site's code changed or it rendered more pages than the
kept profile covers; otherwise it keeps the profile it replayed. The
page cache lets unchanged pages skip rendering, but code and package changes render every
page anyway, as does restoring it on a machine with another time zone or ICU version, and
restoring it costs more. Cache `.kiji/jit` first, add `.kiji/cache` only
when measurements show it pays off, and use `dotnet clean` to remove both.

Publishing also turns off tiered PGO, which cannot pay off within one short process,
unless the project sets `TieredPGO` itself. For the same reason, restoring Kiji for a site's
runtime also restores a `Kiji.Runtime` package of ReadyToRun (precompiled) images of Kiji and
of the Markdig and YamlDotNet versions it uses, for Windows, Linux and macOS on x64 and Arm64.
A site that resolves those versions builds with the images instead of compiling the code on
every publish; set the `KijiReadyToRunDependencies` property to `false` to keep the libraries'
own assemblies. The same package carries the SkiaSharp image library and its native library
for that runtime, so restoring downloads no other platform's.
