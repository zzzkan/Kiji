---
title: Kiji.Sitemaps namespace
navTitle: Kiji.Sitemaps
description: Sitemap registration.
order: 150
section: API reference
---

## `SitemapHostBuilderExtensions`

`AddSitemap(string path = "sitemap.xml", IEnumerable<string>? excludedPaths = null)` lists
every page in `SiteOutputContext.Pages`, which leaves out `404.html`. Each excluded path
removes only the page with that exact path: `preview/` removes `/preview/` but not
`/preview/draft/`. Write a path as it appears in the page URL, percent-encoded or not and
with or without a leading `/`: `posts/my post/`, `posts/my%20post/`, and `/posts/my post/`
remove the same page. The publish fails and names each excluded path that matches no page,
so a typo or a renamed page cannot put a page back into the sitemap unnoticed. A path that `SiteInfo.ResolveUrl` rejects, such as one with a `..`
segment, throws `ArgumentException`, as does a query or fragment, because a page has
neither.

```csharp
builder.AddSitemap(excludedPaths: ["preview/", "internal/status/"]);
```
