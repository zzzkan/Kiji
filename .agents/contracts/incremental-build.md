# Incremental build contract

What a publish or dev reload may reuse, and what keeps that safe. Each statement names the
test or script that fails when it breaks, or is marked `[judgment]` (a decision no check can
make) or `[untested]` (checkable, but nothing checks it yet: add the test and drop the tag).
`IncrementalEquivalenceTests` compares an incremental publish with a from-scratch build after
random edit sequences; extend its edits when a change adds an input kind.

## Reuse

- Ambiguity falls back to rendering: an unknown dependency kind or an unreadable manifest
  renders. (enforced by: IncrementalBuildTests.IncrementalBuild_DependencyOfUnknownKindRendersItsPage,
  IncrementalBuildTests.IncrementalBuild_MalformedManifestFallsBackToFullBuild)
- A page is reused only when global options match. (enforced by:
  IncrementalBuildTests.PageInfo_BaseUrlChangeInvalidatesCachedCanonicalUrls,
  HostConfigurationTests.Publish_RendersPagesAgainWhenConfigurationChanges,
  HostConfigurationTests.Publish_RendersPagesAgainWhenASettingBecomesNull,
  IncrementalEquivalenceTests.IncrementalBuild_AfterAnyEditSequence_MatchesFromScratchBuild)
- Code identity uses compiler MVIDs, framework assemblies included, and unavailable code
  invalidates. (enforced by: BuildFingerprintTests.CodeDependencies_IncludeRootAndTransitiveModuleIdentities,
  BuildFingerprintTests.DynamicCode_HasUnavailableIdentity)
- Route and deterministic parameter fingerprints must match; an unsupported value disables
  reuse. (enforced by: BuildFingerprintTests.SupportedScalars_HaveStableTypeSensitiveHashes,
  BuildFingerprintTests.UnsupportedValues_HaveNoFingerprint,
  BuildFingerprintTests.ParametersWithEmbeddedSeparators_DoNotShareFingerprint,
  IncrementalBuildTests.CopiedModelsAndItemArrays_RenderOnEveryBuild)
- Recorded dependencies must match the current snapshot. (enforced by:
  IncrementalEquivalenceTests.IncrementalBuild_AfterAnyEditSequence_MatchesFromScratchBuild,
  IncrementalBuildTests.IncrementalBuild_ChangedPost_MatchesFromScratchBuild)
- Cached HTML bytes pass SHA-256 verification; missing or corrupt bytes rerender that page.
  (enforced by: IncrementalBuildTests.MissingHtmlBundle_RebuildsAndMatchesCleanOutput)
- Outputs exist or are restored or repaired from verified data. (enforced by:
  IncrementalBuildTests.MissingCache_RendersPagesButPreservesIdenticalFiles_AndRepairsDamage,
  IncrementalEquivalenceTests.IncrementalBuild_AfterAnyEditSequence_MatchesFromScratchBuild)
- Content inputs and cached bytes are compared by hash, never by timestamp. (enforced by:
  IncrementalBuildTests.SameLengthAndTimestamp_ContentChangeIsDetected,
  IncrementalEquivalenceTests.IncrementalBuild_AfterAnyEditSequence_MatchesFromScratchBuild)
- Kiji owns generated HTML and images: in the same output directory a matching size and
  mtime reuse an output; otherwise it is compared with verified bytes. (enforced by:
  IncrementalBuildTests.OwnedOutput_UsesStampWithoutChangingCachedBytes,
  IncrementalBuildTests.OwnedImages_UseStampsAndRestoreVerifiedCache,
  IncrementalBuildTests.OutputStamps_AreNotTrustedInAnotherCheckout)
- External edits to generated output that keep its size and mtime are outside this contract;
  the exception never applies to content inputs. [judgment]
- Static web assets follow the SDK's metadata caching, so their edits must update
  modification times. [judgment]
- Normal SDK caching and ProjectReference properties stay, so shared projects are not built
  with conflicting global properties. (enforced by: tests/PortableCache/Verify-PortableCache.ps1)

## Dependencies

- Markdown body reads record the whole-file hash; front matter reads record the YAML text
  digest against the owning collection source. (enforced by:
  IncrementalBuildTests.MarkdownDigests_TrackMetadataSeparatelyFromTheBody,
  IncrementalBuildTests.MarkdownBodyRead_ByProjectionOrList_InvalidatesTheListing)
- ID lookups and item parameters record the item's whole-file digest, so a body-only edit
  renders pages that look the item up or receive it, even when they read only its front
  matter. (enforced by: IncrementalBuildTests.IdLookup_BodyEdit_RerendersOnlyThePageThatLooksTheItemUp,
  IncrementalBuildTests.ItemParameter_BodyEdit_RerendersOnlyThePageReceivingTheItem)
- Parsed-source reuse still checks the whole file. [untested]
- Enumeration, Count and missing IDs record the collection digest, computed once per
  materialization from ordered IDs and projection digests. (enforced by:
  IncrementalBuildTests.IncrementalBuild_PageEnumeratingTheDictionary_ReRendersWhenAnotherPostChanges,
  ContentCollectionTests.ConcurrentReaders_MaterializeContentOnlyOnce)
- A projection digest covers front matter only, unless the projection called RenderAsync.
  (enforced by: IncrementalBuildTests.MarkdownBodyRead_ByProjectionOrList_InvalidatesTheListing)
- Collection item parameters hash source and ID identity and record item digests; stale
  snapshot items are rejected. (enforced by:
  IncrementalBuildTests.CollectionItemParameters_ReuseAndTrackTheItemWithoutReadingItsSource,
  IncrementalBuildTests.ItemParameterIdentity_DistinguishesServiceKeysWithTheSameDirectoryAndId,
  IncrementalBuildTests.PreviousSnapshotItem_FailsTrackedRenderingAndPlanning_ButCanRenderInDevelopment,
  IncrementalBuildTests.RetainedSharedItem_FailsTheNextPublish)
- Parsed front matter can return in a later snapshot. (enforced by:
  IncrementalBuildTests.CachedFrontMatterItems_StayIdentifiedAcrossSnapshots)
- Strings hash by value; an instance shared by several items is unidentified. (enforced by:
  IncrementalBuildTests.InstancesSharedByItems_LoadAndAreNotIdentifiedAsOneItem)
- Navigation reads of neighboring items invalidate the page when a neighbor changes.
  (enforced by: IncrementalBuildTests.CollectionItemNavigation_ChangingNeighborsRerendersThePage)
- Images record source bytes, processor identity, repair requests and variants. (enforced by:
  IncrementalBuildTests.CaseDistinctImageInputs_InvalidateIndependentlyAndShareIdenticalVariants,
  ImageAssetProcessorRegistrationTests.CustomProcessor_PublishesReusesOutput_AndHonorsOwnership)
- Every referring page records the shared `_images/` outputs and recipes sufficient for
  cache-only repair. (enforced by:
  IncrementalBuildTests.SharedImages_TrackAllReferrersRestoreRepairAndCollectOnlyAfterLastReference,
  IncrementalBuildTests.CacheOnly_RepairsImagesWithoutRenderingHtml)
- Reused pages may keep older custom processor results while newly rendered pages reference
  another immutable version. (enforced by:
  IncrementalBuildTests.SharedCustomImages_KeepCarriedVersionsWhenARecipeIsRegenerated)
- External files follow Markdown's nonportable-page policy: they may render, but cannot
  produce portable page recipes. [untested]
- Source containment and descendant links are checked on reuse and repair as well as
  rendering; LinkTarget, rather than ReparsePoint alone, distinguishes redirects from cloud
  placeholders and deduplicated files. (enforced by:
  IncrementalBuildTests.CachedImages_RejectReplacedLinksWithAndWithoutRepair,
  MarkdownProcessorTests.ImageLinksCannotEscapeWatchedRoots,
  MarkdownProcessorTests.PreviouslyReadPaths_StillRejectReplacementWithSymbolicLinks)
- Any output page rendering an AlwaysRender component is uncacheable, nested and dynamic
  children included. (enforced by: IncrementalBuildTests.AlwaysRender_ChildOrLayout_RefreshesUntrackedState)
- AlwaysRender adds no watchers and clears no image caches; do not reintroduce per-input
  registration APIs. [judgment]
- Content, file hashes and value resolutions are invalidated before each publish and dev
  reload. (enforced by: IncrementalBuildTests.ReusingAppForSameOutput_ReloadsContentAndMatchesFreshBuild)
- Inputs are verified before the manifest is published, including joining verification on
  failure, and conflicting reads within one build fail. (enforced by:
  IncrementalBuildTests.InputChangedDuringRendering_DoesNotReplaceSuccessfulManifest)
- A site-wide setting joins the options fingerprint, every new output is recorded, and
  identities stay source-relative so equivalent checkouts reuse the cache. (enforced by:
  IncrementalBuildTests.CacheOnly_RestoresHtmlInDifferentCheckoutWithoutRendering,
  MarkdownContentSourceTests.RawMarkdown_UsesPortableSourceRelativeKeys,
  tests/PortableCache/Verify-PortableCache.ps1)
- Configuration is read live: default sources do not reload during a publish, so a frozen
  snapshot was rejected. [judgment]

## Publication

- IncrementalBuildPlanner owns planning and manifest publication. [judgment]
- Only `.kiji/cache` (pages) and `.kiji/jit` (publish JIT profile) travel between checkouts;
  the dev server uses `.kiji/dev-site`. (enforced by: tests/PortableCache/Verify-PortableCache.ps1,
  PackageScenarios.Publish_Edit_AndClean)
- Image work stays in private `.kiji/cache/work` (under the publish lease) or
  `.kiji/dev-work`, and abandoned work is removed before the next execution. (enforced by:
  IncrementalBuildTests.DevelopmentImageCleanupFailure_DoesNotPreventRefreshAndRetries)
- Builds sharing a cache are serialized with a lease; page work stays parallel. (enforced by:
  IncrementalBuildTests.ConcurrentPublish_SerializesCacheTransactions)
- The complete immutable HTML bundle is published before its manifest is atomically
  replaced; a failure keeps the last successful manifest and bundle, and retired files are
  collected afterward. (enforced by: IncrementalBuildTests.FailedBuild_KeepsPreviousManifestAndCanRecover,
  IncrementalBuildTests.SuccessfulBuild_ReplacesCachedHtmlAndCollectsRetiredBlobs)
- No-change builds keep manifest and bundle; cache-only restores may update output stamps
  without replacing HTML. (enforced by: IncrementalBuildTests.UnchangedBuild_PreservesManifest_AndRestoreOnlyUpdatesStamps,
  IncrementalBuildTests.SecondBuild_NoChanges_SkipsPagesAndKeepsOutputsIdentical)
- Code changes need not load old HTML; uncacheable pages keep metadata only. [untested]
- Reconciliation covers pages, images, static files and artifacts and removes unknown outputs.
  (enforced by: IncrementalBuildTests.IncrementalBuild_RemovedPost_DeletesOrphanedOutput,
  IncrementalBuildTests.MappedStaticAssets_AreRetainedRepairedAndRetiredByPublicPath,
  IncrementalEquivalenceTests.IncrementalBuild_AfterAnyEditSequence_MatchesFromScratchBuild)
- Static files compare hashes; feeds, sitemaps and custom artifacts always regenerate.
  (enforced by: IncrementalBuildTests.IncrementalBuild_StaticFiles_CopiesOnlyChanges,
  SiteArtifactTests.PublishAsync_RegeneratesBufferedArtifacts_PreservingOnlyUnchangedOutput,
  IncrementalBuildTests.FailedBuild_KeepsPreviousSitemap)
- Planning creates no output directories; a page creates its own when it writes. When the
  output directory does not exist as a build begins, pages write without comparing, read
  their own stamps, and reconciliation reads the rest one file at a time instead of listing
  the tree; stamps from an earlier manifest are cleared. (enforced by:
  IncrementalBuildTests.NewOutputDirectory_RecordsTheStampsAListingReports)
- Missing, corrupt or incompatible manifests trigger full rendering. (enforced by:
  IncrementalBuildTests.IncrementalBuild_MalformedManifestFallsBackToFullBuild,
  IncrementalBuildTests.MissingCache_RendersPagesButPreservesIdenticalFiles_AndRepairsDamage)
- Dev reloads keep built-in immutable variants and retire custom outputs best-effort after
  joining render work. (enforced by: IncrementalBuildTests.DevelopmentBuiltInImages_ReusesVariantsAcrossReloadAndRestart,
  IncrementalBuildTests.DevelopmentCustomImages_CollectRetiredVariantsOnReload)
- Dev reloads never wait for response transmission. (enforced by:
  DevServerTests.ContentRefresh_DoesNotCancelOrWaitForResponseTransmission)
- Ordinary saves and watcher errors do not recreate native watchers; only retargeted content
  links replace theirs. (enforced by: DevServerTests.Serve_ReplacedContentDirectoryStillReceivesChanges,
  DevServerTests.Serve_MultipleMarkdownRoots_ReloadsAfterEditsAndRootReplacement)
- `.kiji/jit` never affects output or reuse, so CI can restore it with or without
  `.kiji/cache`; it is saved atomically under the cache lease after a successful publish.
  (enforced by: PackageScenarios.Publish_Edit_AndClean, PublishJitProfileStampTests.Stamp_ReadsBackWhatItWrote)
- The runtime writes a profile one record at a time, so a publish keeps the one it replayed
  when the stamp shows the same code recorded it, to the end of a publish, over at least as
  many pages. A publish with no profile for its code ends the recording with rendering; the
  next publish records through to the end once. The recording has its own directory because
  removing it is the only way to make the runtime drop it. [untested]

## Code identity

- Release site executables normalize source and revision metadata and omit debug symbols;
  Debug, libraries and tests keep their settings. (enforced by: tests/PortableCache/Verify-BuildModes.ps1)
- MSBuild owns source recompilation; observable CallerFilePath semantics are preserved and
  changed dependency MVIDs invalidate. (enforced by: tests/PortableCache/Verify-PortableCache.ps1)
- Post-compilation binary edits that keep the MVID are outside code change detection.
  [judgment]

## Where tests go

- Planner changes extend `IncrementalBuildTests`; byte, URL, path and stale-source asset
  cases extend `StaticAssetTests`; package journeys extend `Kiji.PackageTests`. Do not add
  another static-asset harness or assert storage optimizations as Kiji behavior. [judgment]
- Cache identity, MSBuild and package changes run
  `dotnet pwsh tests/PortableCache/Verify-PortableCache.ps1` (also a CI job). [judgment]
