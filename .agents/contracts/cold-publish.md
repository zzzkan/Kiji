# Cold publish contract

A publish is one short process whose time is mostly first use of code. Statements are tagged
as in `incremental-build.md`. Measure changes here as `benchmarks/README.md` describes.

## Path

- No reflection where a reader or writer does: the manifest is written by
  BuildManifestSerializer in the serializer's own format, which tests compare. (enforced by:
  BuildManifestSerializerTests.Serialize_WritesTheSerializersBytes,
  BuildManifestSerializerTests.Deserialize_ReadsWhatTheSerializerReads)
- No static initializer loads what a site may not use. [judgment]
- Independent inputs load together: asset manifest, code identity and content; page entries,
  input verification and artifacts. [judgment]
- `MarkdownWarmup` prepares the Markdown and YAML code on a spare processor while the host is
  built; it stays free of side effects and runs the default pipeline. (enforced by:
  MarkdownWarmupTests.Sample_RunsFrontMatterAndEveryDefaultExtension)
- The publish process uses only runtime settings whose effect was measured, and rejected APIs
  carry their measurement as the ban reason. (enforced by:
  PublishRuntimeSettingsTests.PublishProcessUsesOnlyMeasuredRuntimeSettings,
  src/BannedSymbols.txt)

## ReadyToRun

- A site builds for one runtime identifier, so its package restores exactly one
  `Kiji.Runtime.<rid>` with images of Kiji's assemblies and of the exact Markdig and YamlDotNet
  versions Kiji references. (enforced by: PackageScenarios.Publish_UsesSdkDefaultDestination)
- Kiji's assemblies are one version bubble because they ship and load together. [judgment]
- Images keep the IL's metadata and MVID, so code identity and caches are unchanged. (enforced
  by: tests/PortableCache/Verify-PortableCache.ps1)

## Measured and rejected

- Collecting code identity while the host is built contends with the host's own loading;
  warming the component renderer made no difference; skipping the Markdown warm-up while a JIT
  profile replays was slower. [judgment]
- Partial ReadyToRun images from a MIBC profile need dotnet-pgo, which nuget.org does not
  carry. [judgment]
