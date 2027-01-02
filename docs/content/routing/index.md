---
title: Routing
description: Generate fixed and parameterized pages from Razor routes and set a custom 404 page.
order: 30
section: Guides
---

Kiji writes one HTML file for each route, so every URL must be known when you publish.

## Fixed routes

Kiji generates a page for each `@page` route on public, non-abstract components in the
project. No registration is needed:

```razor
@page "/about/"

<h1>About</h1>
```

This generates `about/index.html`, served as `/about/`. `@page "/about"` generates the same
file, so link to `/about/` with the slash. The `/` route generates the root `index.html`.

Kiji decodes each literal URL segment once for its directory name. For example,
`@page "/summer%20sale/"` publishes `summer sale/index.html` at `/summer%20sale/`.
An encoded slash or backslash cannot appear in a segment.

Pages in another assembly, such as a Razor class library, need `AddPageAssembly`. To leave
out one of its pages, register an empty parameter sequence:

```csharp
builder.AddPageAssembly(typeof(SharedPage).Assembly);
builder.AddPageParameters<UnwantedPage>(_ => []);
```

## Parameterized routes

A route with parameters needs `AddPageParameters<TPage>` to supply one parameter set per
page:

```razor
@page "/posts/{Slug}/"

<h1>@Slug</h1>

@code {
    [Parameter] public string Slug { get; set; } = string.Empty;
}
```

```csharp
builder.AddPageParameters<PostPage>(_ =>
[
    new { Slug = "first-post" },
    new { Slug = "second-post" },
]);
```

This generates `posts/first-post/index.html` and `posts/second-post/index.html`. Each set
is an anonymous object or a dictionary with string keys. Names match `[Parameter]`
properties case-insensitively, and values must already have the parameter's type; Kiji
does not convert strings. Route values must be nonempty, fit in one URL segment, and contain
no colon, because they also name output directories.
Return an empty sequence to generate no pages; multiple calls for one component add up.

### Fixed and parameterized routes together

```razor
@page "/blog/"
@page "/blog/page/{Page}/"

@code {
    [Parameter] public int Page { get; set; } = 1;
}
```

```csharp
builder.AddPageParameters<BlogIndex>(_ => [new { Page = 2 }, new { Page = 3 }]);
```

This generates `blog/index.html` with the default `Page`, plus `blog/page/2/index.html`
and `blog/page/3/index.html`. With several parameterized routes, each set is rendered at
all of them and must supply all of their values.

## Passing values that are not in the URL

Properties that match route parameters build the URL; the others are only passed to the
component. Pass the collection item directly without putting it in the URL:

```csharp
builder.AddPageParameters<PostPage>(services => services
    .GetRequiredService<ContentCollection<Post>>()
    .Select(post => new { post.Slug, Post = post }));
```

Declare `[Parameter] public Post Post { get; set; } = default!;` on the page. Passing the
same collection instance supports HTML reuse; a copy constructed in the factory does not.

Every supplied name must match a component parameter. Omitted parameters keep their
defaults, and `EditorRequired` is not enforced. A component with only fixed routes can
receive one parameter set, which replaces its default values.

## Route limits

Kiji must know every output path in advance, so it rejects optional parameters (`{id?}`),
constraints (`{id:int}`), catch-all parameters (`{*path}`), and composite segments
(`post-{id}`), as well as `.` and `..` segments and route values, and a colon in either.
Missing values, values of the wrong type, unknown names, and duplicate output paths also fail
before any page is rendered.

## Pages that require authorization

Anyone can read a published page, so Kiji cannot enforce `[Authorize]`. If a page has the
attribute, publishing fails before any page is rendered and names the component. The
development server reports the same error. The attribute also counts when it comes from a
base class or from `@attribute` in `_Imports.razor`.

To leave the page out, do what fits the page:

- Delete its `@page` directive.
- Register an empty parameter sequence, as in [Fixed routes](#fixed-routes). If the page has
  fixed and parameterized routes, the sequence leaves out only the parameterized ones.
- For the not-found page, remove or replace the `UseNotFoundPage` registration.

If everyone may read the page, publish it by adding `[AllowAnonymous]`:

```razor
@attribute [Microsoft.AspNetCore.Authorization.AllowAnonymous]
```

Kiji ignores `[Authorize]` on layouts and other components that are not pages, as Blazor
does. The not-found page is a page even without an `@page` directive.

## Not-found pages

Create a Razor component for the 404 page. The component can omit the `@page` directive.

```razor
<h1>Page not found</h1>
```

Register the component with `UseNotFoundPage<TPage>()`.

```csharp
builder.UseNotFoundPage<NotFoundPage>();
```

Kiji writes the component as `404.html` at the output root. The development server
renders it with HTTP 404 for unmatched paths. A direct request to `/404.html` returns
HTTP 200.

If the component declares one `@page` route, Kiji replaces that route with `/404.html`.
Kiji rejects multiple route declarations and `AddPageParameters<TPage>` for the
registered component.
