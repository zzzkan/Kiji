# Markdown and images

Kiji loads Markdown files with YAML front matter into a typed collection that pages render,
and publishes local images beside them as responsive WebP images.

## Sub-features

- `markdown-front-matter` renders front matter values, such as the title, into the page.
- `markdown-body` renders the Markdown body as HTML.
- `markdown-images` replaces a local image with WebP variants in a `srcset`.
- `markdown-invalid` fails the publish on malformed front matter.

## How to get to it (user POV)

- Add `*.md` files under `content/` and register `AddMarkdownContent`.
- Reference a local image from Markdown, such as `![Alt](photo.png)`.

## Driving it with dotnet and the VerifySite helpers

Preconditions:

- Baseline preconditions from the README.
- A publish from [publish.md](./publish.md) exists at `artifacts/verify/<run>/site`.

- **Front matter.** Run
  `grep -o "<title>[^<]*" artifacts/verify/<run>/site/docs/markdown/index.html`. It prints
  `<title>Markdown and images - Kiji`, the `title` from `docs/content/markdown/index.md`.
- **Body.** Run `grep -c "<h2" artifacts/verify/<run>/site/docs/markdown/index.html`. It
  prints a count matching the `## ` headings in the source.
- **Images.** Run
  `grep -o '<img[^>]*>' artifacts/verify/<run>/site/docs/getting-started/index.html | head -1`.
  The tag has `src` and `srcset` pointing at `/_images/smallest-site.png.<hash>.<width>w.webp`
  with 320w, 640w and 900w variants, and each file exists under
  `artifacts/verify/<run>/site/_images/`.
- **Invalid front matter.** Covered by the failure journey in [publish.md](./publish.md).

## Gotchas

- Image file names contain a content hash. Assert the pattern, not a fixed hash.
- The served page on the dev server uses the same image URLs; a missing variant shows as a
  failed same-origin request in `screenshot.mjs`.
