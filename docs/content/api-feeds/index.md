---
title: Kiji.Feeds namespace
navTitle: Kiji.Feeds
description: RSS feed registration and feed items.
order: 140
section: API reference
---

## `RssFeedHostBuilderExtensions`

`AddRssFeed(Func<IServiceProvider, IEnumerable<FeedItem>> items, string path = "feed.xml")`
writes an RSS 2.0 feed with items in the given order. The channel's title, description,
language, and URLs come from `SiteInfo`. Pass the output file path as it appears on disk.
For example, `rss/news#ja.xml` gives the feed a self link ending in `rss/news%23ja.xml`.

See [Recipes](../recipes/#rss-feed) for examples.

## `FeedItem`

`FeedItem(string Title, string Description, DateTimeOffset PublishedAt, string RelativePath)`
describes one item. `RelativePath` takes any path that
[`SiteInfo.ResolveUrl`](../api-kiji/#siteinfo) accepts, such as `posts/hello/`,
`/posts/hello/#comments`, or `""` for the home page, and the item links to the URL it
returns. The `RelativePath` property drops a leading `/`.

Each item must link to a page the site generates, ignoring a query or fragment, such as
`posts/hello/` for the page at `/posts/hello/`. Letter case must match, because most hosts
serve `/Posts/hello/` as a different address. Otherwise the publish fails and names the
feed and the item's path, so a slug that no longer matches the page's route stops the
publish instead of shipping a broken link.

The constructor throws `ArgumentException` for a path that `SiteInfo.ResolveUrl` rejects,
such as an absolute URL, a `..` segment, or surrounding whitespace, and for a title or
description containing a character XML cannot represent. This includes unpaired UTF-16
surrogates and control characters other than tab, carriage return, and line feed.
