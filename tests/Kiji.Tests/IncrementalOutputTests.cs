using SkiaSharp;
using Xunit;

namespace Kiji.Tests;

public sealed class IncrementalOutputTests : IncrementalTestSite
{
    [Fact]
    public async Task FirstPublish_RefusesAnExistingDirectoryBeforeWritingOrRemovingFiles()
    {
        var root = CreateSiteRoot("existing-output");
        var output = Directory.CreateDirectory(Path.Combine(root, "dist"));
        var source = Path.Combine(output.FullName, "About.razor");
        await File.WriteAllTextAsync(source, "@page \"/about\"");
        var original = await File.ReadAllBytesAsync(source);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));

        Assert.Contains("empty output directory", error.Message, StringComparison.Ordinal);
        Assert.Equal(original, await File.ReadAllBytesAsync(source));
        Assert.False(File.Exists(Path.Combine(output.FullName, "index.html")));
    }

    [Fact]
    public async Task LegacyOutput_RequiresMatchingFilesBeforeTakingOwnership()
    {
        var root = CreateSiteRoot("legacy-output");
        await BuildAsync(root);
        var output = Path.Combine(root, "dist");
        var marker = Path.Combine(output, ".kiji-output");
        Directory.Delete(marker);
        var page = Path.Combine(output, "md", "stable", "index.html");
        var original = await File.ReadAllBytesAsync(page);
        await File.WriteAllTextAsync(page, "edited");

        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));
        Assert.Equal("edited", await File.ReadAllTextAsync(page));

        await File.WriteAllBytesAsync(page, original);
        var extra = Path.Combine(output, "About.razor");
        await File.WriteAllTextAsync(extra, "source");
        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));
        Assert.Equal("source", await File.ReadAllTextAsync(extra));

        File.Delete(extra);
        await BuildAsync(root);
        Assert.True(Directory.Exists(marker));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OutputDirectoryContainingGit_IsRefusedBeforeAnythingIsRemoved(bool directory)
    {
        var root = CreateSiteRoot("git-output");
        var distDir = Path.Combine(root, "dist");
        var git = Path.Combine(distDir, ".git");
        var existing = Path.Combine(distDir, "existing.txt");
        Directory.CreateDirectory(distDir);
        await File.WriteAllTextAsync(existing, "not produced");
        if (directory)
        {
            Directory.CreateDirectory(git);
            await File.WriteAllTextAsync(Path.Combine(git, "HEAD"), "ref: refs/heads/gh-pages");
        }
        else
        {
            await File.WriteAllTextAsync(git, "gitdir: ../.git/worktrees/dist");
        }

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));

        Assert.Contains(".git", error.Message, StringComparison.Ordinal);
        Assert.Equal("not produced", await File.ReadAllTextAsync(existing));
        Assert.True(Path.Exists(git));
        Assert.False(File.Exists(Path.Combine(distDir, "index.html")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OutputDirectoryContainingANestedRepository_IsRefusedBeforeAnythingIsRemoved(bool directory)
    {
        var root = CreateSiteRoot("nested-git-output");
        await BuildAsync(root);
        var distDir = Path.Combine(root, "dist");
        var git = Path.Combine(distDir, "blog", ".git");
        var post = Path.Combine(distDir, "blog", "post.md");
        var stray = Path.Combine(distDir, "stray.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(git)!);
        if (directory)
        {
            Directory.CreateDirectory(git);
            await File.WriteAllTextAsync(Path.Combine(git, "HEAD"), "ref: refs/heads/main");
        }
        else
        {
            await File.WriteAllTextAsync(git, "gitdir: ../../.git/modules/blog");
        }
        await File.WriteAllTextAsync(post, "not produced");
        await File.WriteAllTextAsync(stray, "not produced");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));

        Assert.Contains("blog/.git", error.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(directory ? Path.Combine(git, "HEAD") : git));
        Assert.Equal("not produced", await File.ReadAllTextAsync(post));
        Assert.Equal("not produced", await File.ReadAllTextAsync(stray));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OutputLinks_AreRemovedWithoutTouchingWhatTheyPointTo(bool directoryLink)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() && !directoryLink, "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("output-link");
        await BuildAsync(root);
        var outside = Path.Combine(_testDir, "outside");
        var photo = Path.Combine(outside, "photo.jpg");
        var nested = Path.Combine(outside, "nested", "photo.jpg");
        var empty = Path.Combine(outside, "empty");
        Directory.CreateDirectory(Path.GetDirectoryName(nested)!);
        Directory.CreateDirectory(empty);
        await File.WriteAllTextAsync(photo, "keep");
        await File.WriteAllTextAsync(nested, "keep");
        var link = Path.Combine(root, "dist", "linked");
        using var createdLink = directoryLink ? await DirectoryLink.CreateAsync(link, outside) : null;
        if (createdLink is null) { File.CreateSymbolicLink(link, photo); }

        await BuildAsync(root);

        Assert.False(Path.Exists(link));
        Assert.Equal("keep", await File.ReadAllTextAsync(photo));
        Assert.Equal("keep", await File.ReadAllTextAsync(nested));
        Assert.True(Directory.Exists(empty));
    }

    public static MatrixTheoryData<string, bool> WrittenPaths { get; } = new(
        ["app.css", "md/stable/index.html", "md/stable", "md", "_images", "_images/*.webp"], [false, true]);

    [Theory]
    [MemberData(nameof(WrittenPaths))]
    public async Task OutputLinkWhereTheSiteWrites_IsRefusedBeforeAnythingChanges(string path, bool cleaned)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() && Path.HasExtension(path), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("output-link-written");
        var distDir = Path.Combine(root, "dist");
        TestImages.WritePng(Path.Combine(root, "content", "photo.png"), 32, 32, SKColors.Red);
        await WritePostAsync(root, "photo", "Photo", "![Photo](photo.png)");
        await BuildAsync(root);
        var link = path.Contains('*')
            ? Assert.Single(Directory.GetFiles(Path.Combine(distDir, "_images"), "*.webp", SearchOption.AllDirectories))
            : Path.Combine(distDir, path);
        var outside = Directory.CreateDirectory(Path.Combine(_testDir, "outside")).FullName;
        var target = Path.Combine(outside, "target");
        Directory.Move(link, target);
        foreach (var file in Directory.GetFiles(outside, "*", SearchOption.AllDirectories)) { await File.WriteAllTextAsync(file, "keep"); }
        using var directoryLink = Directory.Exists(target) ? await DirectoryLink.CreateAsync(link, target) : null;
        if (directoryLink is null) { File.CreateSymbolicLink(link, target); }
        await File.WriteAllTextAsync(Path.Combine(distDir, "stray.txt"), "not produced");
        if (cleaned) { Directory.Delete(Path.Combine(root, ".kiji"), recursive: true); }
        await WritePostAsync(root, "changing", "Changing Post", "Edited body.");
        var outsideBefore = DirectorySnapshot.Read(outside);
        var outputBefore = DirectorySnapshot.Read(distDir);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));

        Assert.Contains($"'{Path.GetRelativePath(distDir, link).Replace('\\', '/')}'", error.Message, StringComparison.Ordinal);
        outsideBefore.AssertMatches(outside);
        outputBefore.AssertMatches(distDir);
    }

    [Fact]
    public async Task OutputLinkToAMissingFile_IsRefusedWithoutCreatingTheFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("output-link-missing");
        await BuildAsync(root);
        var link = Path.Combine(root, "dist", "app.css");
        var missing = Path.Combine(_testDir, "missing.css");
        File.Delete(link);
        File.CreateSymbolicLink(link, missing);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));

        Assert.Contains("'app.css'", error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(missing));
    }

    [Fact]
    public async Task OutputBelowALink_IsUpdated()
    {
        var root = CreateSiteRoot("linked-site");
        var link = Path.Combine(_testDir, "site-link");
        using var siteLink = await DirectoryLink.CreateAsync(link, root);
        await BuildAsync(link);
        await WritePostAsync(root, "changing", "Changing Post", "Edited body.");

        await BuildAsync(link);

        Assert.Contains("Edited body.", await File.ReadAllTextAsync(Path.Combine(root, "dist", "md", "changing", "index.html")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SyncedOutput_IsUpdated()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows marks synced files as reparse points.");
        var root = CreateSiteRoot("synced-output");
        await BuildAsync(root);
        using var synced = SyncedDirectory.Create(Path.Combine(root, "dist"));
        await WritePostAsync(root, "added", "Added Post", "Added body.");
        await WritePostAsync(root, "changing", "Changing Post", "Edited body.");
        File.Delete(Path.Combine(root, "content", "stable.md"));

        await BuildAsync(root);

        var posts = Path.Combine(root, "dist", "md");
        Assert.Contains("Added body.", await File.ReadAllTextAsync(Path.Combine(posts, "added", "index.html")), StringComparison.Ordinal);
        Assert.Contains("Edited body.", await File.ReadAllTextAsync(Path.Combine(posts, "changing", "index.html")), StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(posts, "stable")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MarkedOutputReachedThroughALink_IsRefusedBeforeAnythingIsRemoved(bool linkMarker)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("marked-output-link");
        var distDir = Path.Combine(root, "dist");
        var outside = Path.Combine(_testDir, "outside-output");
        await BuildAsync(root);
        var link = linkMarker ? Path.Combine(distDir, ".kiji-output") : distDir;
        Directory.Move(link, outside);
        Directory.CreateSymbolicLink(link, outside);
        var stray = Path.Combine(distDir, "stray.txt");
        await File.WriteAllTextAsync(stray, "not produced");

        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));

        Assert.Equal(outside, new DirectoryInfo(link).LinkTarget);
        Assert.Equal("not produced", await File.ReadAllTextAsync(stray));
    }

    [Fact]
    public async Task DerivedOutputs_AreKeptOnlyWhileListedForTheOutputDirectory()
    {
        var root = CreateSiteRoot("derived");
        var distDir = Path.Combine(root, "dist");
        var list = Path.Combine(root, "obj", "derived-outputs.txt");
        await BuildAsync(root, derivedOutputs: list);
        var compressed = Path.Combine(distDir, "index.html.gz");
        var nested = Path.Combine(distDir, "md", "stable", "index.html.br");
        var listedForAnotherOutput = Path.Combine(distDir, "index.html.br");
        foreach (var file in new[] { compressed, nested, listedForAnotherOutput })
        {
            await File.WriteAllTextAsync(file, "derived");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(list)!);
        await File.WriteAllLinesAsync(list, [compressed, nested, Path.Combine(root, "other-dist", "index.html.br")]);

        await BuildAsync(root, derivedOutputs: list);

        Assert.Equal("derived", await File.ReadAllTextAsync(compressed));
        Assert.Equal("derived", await File.ReadAllTextAsync(nested));
        Assert.False(File.Exists(listedForAnotherOutput));

        File.Delete(list);
        await BuildAsync(root, derivedOutputs: list);

        Assert.False(File.Exists(compressed));
        Assert.False(File.Exists(nested));
    }

    [Fact]
    public async Task DerivedOutputs_ModifiedAfterTheListWasWritten_AreRemoved()
    {
        var root = CreateSiteRoot("derived-modified");
        var distDir = Path.Combine(root, "dist");
        var list = Path.Combine(root, "obj", "derived-outputs.txt");
        await BuildAsync(root, derivedOutputs: list);
        var unchanged = Path.Combine(distDir, "index.html.gz");
        var edited = Path.Combine(distDir, "index.html.br");
        var producedBySite = Path.Combine(distDir, "app.css");
        await File.WriteAllTextAsync(unchanged, "derived");
        await File.WriteAllTextAsync(edited, "edited");
        Directory.CreateDirectory(Path.GetDirectoryName(list)!);
        await File.WriteAllLinesAsync(list, [unchanged, edited, producedBySite]);
        var listed = DateTime.UtcNow.AddHours(-1);
        File.SetLastWriteTimeUtc(list, listed);
        File.SetLastWriteTimeUtc(unchanged, listed);
        File.SetLastWriteTimeUtc(edited, listed.AddMinutes(1));

        await BuildAsync(root, derivedOutputs: list);

        Assert.Equal("derived", await File.ReadAllTextAsync(unchanged));
        Assert.False(File.Exists(edited));
    }

    [Fact]
    public async Task DerivedOutputs_ReplacedByALink_AreRemoved()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("derived-link");
        var list = Path.Combine(root, "obj", "derived-outputs.txt");
        var outside = Path.Combine(_testDir, "outside.gz");
        var link = Path.Combine(root, "dist", "index.html.gz");
        await BuildAsync(root, derivedOutputs: list);
        await File.WriteAllTextAsync(outside, "keep");
        File.CreateSymbolicLink(link, outside);
        Directory.CreateDirectory(Path.GetDirectoryName(list)!);
        await File.WriteAllLinesAsync(list, [link]);
        File.SetLastWriteTimeUtc(list, DateTime.UtcNow.AddHours(1));

        await BuildAsync(root, derivedOutputs: list);

        Assert.False(Path.Exists(link));
        Assert.Equal("keep", await File.ReadAllTextAsync(outside));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DerivedOutputs_StopListingAFileTheSiteNowProduces(bool newOutputDirectory)
    {
        var root = CreateSiteRoot("derived-produced");
        var distDir = Path.Combine(root, "dist");
        var list = Path.Combine(root, "obj", "derived-outputs.txt");
        await BuildAsync(root, derivedOutputs: list);
        var worker = Path.Combine(distDir, "service-worker.js");
        var compressed = Path.Combine(distDir, "index.html.gz");
        await File.WriteAllTextAsync(worker, "published worker");
        await File.WriteAllTextAsync(compressed, "derived");
        Directory.CreateDirectory(Path.GetDirectoryName(list)!);
        await File.WriteAllLinesAsync(list, [worker, compressed]);
        await File.WriteAllTextAsync(Path.Combine(root, "static", "service-worker.js"), "static worker");
        if (newOutputDirectory) { Directory.Delete(distDir, recursive: true); }

        await BuildAsync(root, derivedOutputs: list);

        Assert.Equal("static worker", await File.ReadAllTextAsync(worker));
        Assert.Equal([compressed], await File.ReadAllLinesAsync(list));
    }

    [Fact]
    public async Task IncrementalBuild_RemovedPost_DeletesOrphanedOutput()
    {
        var root = CreateSiteRoot("site");
        await BuildAsync(root);

        var removedPage = Path.Combine(root, "dist", "md", "changing", "index.html");
        Assert.True(File.Exists(removedPage));

        File.Delete(Path.Combine(root, "content", "changing.md"));
        await BuildAsync(root);

        Assert.False(File.Exists(removedPage));
        Assert.False(Directory.Exists(Path.Combine(root, "dist", "md", "changing")));
        Assert.True(File.Exists(Path.Combine(root, "dist", "md", "stable", "index.html")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnedOutput_UsesStampWithoutChangingCachedBytes(bool preserveStamp)
    {
        var root = CreateSiteRoot("site");
        var renders = 0;
        void Record() { Interlocked.Increment(ref renders); }
        await BuildAsync(root, Record);
        var initialRenders = renders;

        var pagePath = Path.Combine(root, "dist", "md", "stable", "index.html");
        var original = await File.ReadAllBytesAsync(pagePath);
        var stamp = File.GetLastWriteTimeUtc(pagePath);
        var damaged = original.ToArray();
        damaged[0] ^= 1;
        await File.WriteAllBytesAsync(pagePath, damaged);
        File.SetLastWriteTimeUtc(pagePath, preserveStamp ? stamp : stamp.AddMinutes(-1));

        await BuildAsync(root, Record);

        Assert.Equal(initialRenders, renders);
        Assert.Equal(preserveStamp ? damaged : original, await File.ReadAllBytesAsync(pagePath));
        File.Delete(pagePath);
        await BuildAsync(root, Record);
        Assert.Equal(initialRenders, renders);
        Assert.Equal(original, await File.ReadAllBytesAsync(pagePath));
    }

    [Fact]
    public async Task IncrementalBuild_StaticFiles_CopiesOnlyChanges()
    {
        var root = CreateSiteRoot("site");
        await BuildAsync(root);

        var existingDest = Path.Combine(root, "dist", "app.css");
        var stampBefore = File.GetLastWriteTimeUtc(existingDest);

        await File.WriteAllTextAsync(Path.Combine(root, "static", "extra.txt"), "new static file");
        await BuildAsync(root);

        Assert.Equal(stampBefore, File.GetLastWriteTimeUtc(existingDest));
        Assert.True(File.Exists(Path.Combine(root, "dist", "extra.txt")));
    }
}
