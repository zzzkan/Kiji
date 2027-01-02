---
title: Deployment
description: Publish to GitHub Pages or another static host, including under a subpath.
order: 50
section: Guides
---

`dotnet publish -o dist` writes the site to `dist/` as static files only, ready to upload to any
static host. Before publishing, set `SiteInfo.BaseUrl` to the site's final public URL;
Kiji uses it for page, feed, sitemap, and image URLs.

Choose a new or empty directory for the first publish. Kiji creates an empty
`.kiji-output/` directory there to mark the destination for reuse, even after
`dotnet clean`. Keep that directory empty and in place. Any Kiji project can replace
the contents of a marked destination.

When upgrading, Kiji can reuse an unmarked destination if the last publish manifest
matches the destination and its files. Kiji checks page and image hashes, but the
manifest records only paths for static files and custom artifacts. If verification
fails, publish to a new directory and check the old files before removing them.

Publishing makes `dist/` match the site: it removes files in `dist/` that the publish did
not produce, and removes links without following them. If a link is at a path the site
writes, in a directory above such a path, or anywhere in `_images/`, publishing stops
before it changes `dist/` and names the link. Put files that the host needs, such as
`CNAME`, in `wwwroot/` so that every publish includes them. Publishing refuses an output
directory that contains `.git` at any depth, such as a `gh-pages` worktree or a nested
repository. Publish to another directory and copy the site from there.

When you copy the site into a directory that has other files, leave out `.kiji-output/`:

```bash
rsync -a --exclude='/.kiji-output/' dist/ ../www/
```

With the marker in `../www/`, a later `dotnet publish -o ../www` removes your other files
there. Leaving it out of the copy does not remove a marker that an earlier copy put in
`../www/`, so delete `../www/.kiji-output/` if it exists.

An output can change between a file and a directory, such as `archive` and
`archive/2026.txt`. If a file the last successful publish did not write is in the way,
publishing stops. Publish to a new directory in that case.

A publish that fails can leave `dist/` partly updated, so deploy only after a successful
publish. The next successful publish brings `dist/` back in line with the site.

Publishing replaces a changed file with a new one instead of writing into it. A program
that reads `dist/` never sees part of a file, and a backup made with hard links keeps the old
content. A read-only file in `wwwroot/` is published as a writable file.

## Publish under a subpath

When the site is not at the domain root, such as a GitHub Pages project site, include the
path in `BaseUrl`:

```csharp
BaseUrl = new Uri("https://your-name.github.io/my-site/"),
```

Build page links with `Site.ResolveUrl` and asset links with `Assets`; both then include
`/my-site/`. Links written as `/docs/` do not.

```razor
@inject SiteInfo Site

<a href="@(Site.ResolveUrl("docs/").AbsolutePath)">Docs</a>
<link rel="stylesheet" href="@Assets["css/app.css"]" />
```

The path does not become a directory in `dist/`: upload the contents of `dist/` so that
`dist/index.html` is served at `/my-site/`. The development server uses the same path, at
<http://localhost:8080/my-site/>, and returns 404 outside it, so a missing base path shows
up before deployment.

## GitHub Pages with Actions

In the repository settings, set the Pages source to **GitHub Actions**, then add this
workflow, replacing `MySite` with the project directory:

```yaml
name: Deploy site

on:
  push:
    branches: [main]
  workflow_dispatch:

permissions:
  contents: read
  pages: write
  id-token: write

concurrency:
  group: pages
  cancel-in-progress: true

jobs:
  deploy:
    environment:
      name: github-pages
      url: ${{ steps.deployment.outputs.page_url }}
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v7
      - uses: actions/setup-dotnet@v6
        with:
          dotnet-version: "10.0.x"

      - working-directory: MySite
        run: dotnet publish -o dist

      - uses: actions/configure-pages@v6
      - uses: actions/upload-pages-artifact@v5
        with:
          path: MySite/dist
      - id: deployment
        uses: actions/deploy-pages@v5
```

## Other static hosts

On Netlify, Vercel, Cloudflare Pages, and similar services, use `dotnet publish -o dist` as the
build command and `dist` as the output directory. The build environment needs the .NET 10
SDK or later; otherwise, publish in your own CI and upload `dist/`.

Check that the host serves `about/index.html` for `/about/` and uses `404.html`, written by
`UseNotFoundPage`, for unmatched paths.

## Compression

Kiji can also precompress your site. Add this to the project's `<PropertyGroup>`:

```xml
<CompressionEnabled>true</CompressionEnabled>
```

Publishing then writes `.gz` and `.br` copies of HTML, CSS, JavaScript, JSON, XML, SVG, and
text files next to the originals, for servers that send precompressed files, such as nginx
with `gzip_static` or Caddy with `precompressed`. Publishing again replaces files edited in
`dist/`, compressed copies included, so make changes in the site.

GitHub Pages, Netlify, Vercel, and Cloudflare Pages compress responses themselves, so
leave the setting off for them; it is off by default.

## Service worker

A service worker can cache the site for offline reading. Declare it as in a Blazor project,
including `PublishedContent`, the worker to publish:

```xml
<PropertyGroup>
  <ServiceWorkerAssetsManifest>service-worker-assets.js</ServiceWorkerAssetsManifest>
</PropertyGroup>
<ItemGroup>
  <ServiceWorker Include="wwwroot/service-worker.js"
                 PublishedContent="wwwroot/service-worker.published.js" />
</ItemGroup>
```

Publishing writes `service-worker-assets.js`, which lists every published file with its
hash, and publishes `service-worker.published.js` as `service-worker.js`. Load the list in
the published worker with `self.importScripts('./service-worker-assets.js')`.
`dotnet watch` serves `wwwroot/service-worker.js` instead.

Choose distinct output paths for the worker script and its manifest. If either path
matches a page, static file, or artifact, Kiji reports the collision before writing
the site. For example, setting `ServiceWorkerAssetsManifest` to `index.html` would
overwrite the home page, so publishing fails.
