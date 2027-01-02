using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Kiji.RepositoryTests;

public sealed partial class ReleaseChecksTests : IDisposable
{
    private const string Passed = "10/1 10:00 push completed success";

    private static readonly string[] Release =
    [
        "Kiji.Runtime.linux-arm64 1.0.0",
        "Kiji.Runtime.linux-x64 1.0.0",
        "Kiji.Runtime.osx-arm64 1.0.0",
        "Kiji.Runtime.osx-x64 1.0.0",
        "Kiji.Runtime.win-arm64 1.0.0",
        "Kiji.Runtime.win-x64 1.0.0",
        "Kiji 1.0.0",
    ];

    private readonly BuildWorkspace workspace = new(Directory.CreateTempSubdirectory("kiji-release-checks-").FullName);

    [Theory]
    [InlineData("v1.0.0", Passed)]
    [InlineData("v1.0.0-rc.1", Passed)]
    [InlineData("v1.0.0", "10/1 10:00 push completed failure", "11/1 11:00 push completed success")]
    [InlineData("v1.0.0", "11/1 11:00 workflow_dispatch completed success", "10/1 10:00 push completed failure")]
    public void TagOnACommitOfMainThatPassedCiIsAccepted(string tag, params string[] runs)
    {
        CommitTwice();
        Git("checkout", "--quiet", "--detach", "HEAD~1");
        Git("tag", tag);

        AssertAccepted(CheckTag(tag, runs));
    }

    [Theory]
    [InlineData("v1.0")]
    [InlineData("1.0.0")]
    [InlineData("v01.0.0")]
    [InlineData("v1.0.0-rc")]
    [InlineData("v1.0.0-preview.1")]
    [InlineData("v1.0.0+build")]
    public void TagOfAnotherFormIsRefused(string tag)
    {
        CommitTwice();
        Git("tag", tag);

        AssertRefused(CheckTag(tag, [Passed]), $"'{tag}' is not a release tag");
    }

    [Theory]
    [InlineData("HEAD~1", "HEAD", "HEAD", "v1.0.0 does not point to HEAD")]
    [InlineData(null, "HEAD", "HEAD", "v1.0.0 does not point to HEAD")]
    [InlineData("HEAD", "HEAD~1", "HEAD", "is not on origin/main")]
    [InlineData("HEAD", "HEAD", "HEAD~1", "CI has not run for")]
    public void TagTheMainBranchAndCiMustAgreeOnTheCommit(string? tagged, string main, string tested, string reason)
    {
        CommitTwice();
        Git("update-ref", "refs/remotes/origin/main", main);
        if (tagged is not null)
        {
            Git("tag", "v1.0.0", tagged);
        }

        AssertRefused(CheckTag("v1.0.0", [Passed], tested), reason);
    }

    [Theory]
    [InlineData("CI has not run for")]
    [InlineData("CI has not run for", "10/1 10:00 pull_request completed success")]
    [InlineData("is queued", "10/1 10:00 push queued")]
    [InlineData("is in_progress", "10/1 10:00 push in_progress")]
    [InlineData("is completed cancelled", "10/1 10:00 push completed cancelled")]
    [InlineData("is completed failure", "10/1 10:00 push completed failure")]
    [InlineData("is completed failure", "11/1 11:00 push completed failure", "10/1 10:00 push completed success")]
    [InlineData("is completed failure", "11/1 11:00 workflow_dispatch completed failure", "10/1 10:00 push completed success")]
    [InlineData("is completed failure", "11/1 11:00 push completed failure", "10/2 12:00 push completed success")]
    public void TagWithoutPassingCiIsRefused(string reason, params string[] runs)
    {
        CommitTwice();
        Git("tag", "v1.0.0");

        AssertRefused(CheckTag("v1.0.0", runs), reason);
    }

    [Theory]
    [InlineData("HEAD~1", "failure", true)]
    [InlineData("HEAD~1", "cancelled", true)]
    [InlineData("HEAD~1", "success", true)]
    [InlineData("HEAD~1", null, true)]
    [InlineData("HEAD~1", "skipped", false)]
    [InlineData("HEAD", "failure", false)]
    public void TagBelongsToTheCommitThatStartedToPublishIt(string released, string? push, bool refused)
    {
        CommitTwice();
        Git("tag", "v1.0.0");

        var result = CheckTag("v1.0.0", [Passed], release: new(Git("rev-parse", released), [push, "skipped"]));

        if (refused)
        {
            AssertRefused(result, $"v1.0.0 belongs to {Git("rev-parse", released)}");
        }
        else
        {
            AssertAccepted(result);
        }
    }

    [Fact]
    public void TagIsRefusedWhenGitHubCannotSayWhetherCiPassed()
    {
        CommitTwice();
        Git("tag", "v1.0.0");

        AssertRefused(CheckTag("v1.0.0", [Passed], apiPath: "/unavailable"), "404 (Not Found)");
    }

    [Fact]
    public void TagAndPackagesAreCheckedAgainBetweenTheApprovalAndTheLogin()
    {
        var workflow = File.ReadAllText(Path.Combine(RepositoryFiles.Root, ".github/workflows/release.yml"));
        var job = Assert.Single(JobStart().Split(workflow), text => text.Contains("environment: nuget", StringComparison.Ordinal));

        var beforeLogin = job.Split("uses: NuGet/login@")[0];

        Assert.NotEqual(job, beforeLogin);
        Assert.Contains("run: ./tools/Assert-ReleaseTag.ps1", beforeLogin, StringComparison.Ordinal);
        Assert.Contains("run: ./tools/Assert-ReleasePackages.ps1", beforeLogin, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("Kiji.Runtime.win-x64 1.0.0", "Kiji.Runtime.win-x64 1.0.1", "unexpected Kiji.Runtime.win-x64 1.0.1")]
    [InlineData("Kiji.Runtime.win-x64 1.0.0", null, "missing Kiji.Runtime.win-x64 1.0.0")]
    [InlineData(null, "Kiji.Runtime.linux-musl-x64 1.0.0", "unexpected Kiji.Runtime.linux-musl-x64 1.0.0")]
    public void PackagesMustBeExactlyThoseOfTheTag(string? removed, string? added, string? refusal)
    {
        foreach (var package in Release.Where(package => package != removed).Concat(added is null ? [] : [added]))
        {
            WritePackage(package);
        }

        var result = RunScript("Assert-ReleasePackages.ps1", [], "-Tag", "v1.0.0", "-Directory", workspace.Root);

        if (refusal is null)
        {
            AssertAccepted(result);
        }
        else
        {
            AssertRefused(result, refusal);
        }
    }

    [Fact]
    public void FirstReleasePublishesTheRuntimePackagesBeforeKiji()
    {
        WriteRelease("A");
        using var feed = new PackageFeed(workspace.Root);

        AssertAccepted(Push(feed));

        Assert.Equal([.. Release.Select(package => $"{package} A"), "Kiji 1.0.0 symbols"], feed.Received);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    public void RerunOfTheSameBuildPublishesWhatIsMissing(int alreadyPublished)
    {
        WriteRelease("A");
        using var feed = new PackageFeed(workspace.Root);
        feed.Publish(Release[..alreadyPublished], "A");

        AssertAccepted(Push(feed));

        Assert.Equal([.. Release.Select(package => $"{package} A"), "Kiji 1.0.0 symbols"], feed.Received);
    }

    [Theory]
    [InlineData("Kiji.Runtime.linux-arm64 1.0.0")]
    [InlineData("Kiji 1.0.0")]
    public void AnotherBuildPublishesNothingOnceTheVersionHasAPackage(string published)
    {
        WriteRelease("B");
        using var feed = new PackageFeed(workspace.Root);
        feed.Publish([published], "A");

        AssertRefused(Push(feed), "is already published from another build, so nothing was pushed");

        Assert.Equal([$"{published} A"], feed.Received);
    }

    [Fact]
    public void AnotherBuildStopsAtAPackageTheFeedDoesNotServeYet()
    {
        WriteRelease("B");
        using var feed = new PackageFeed(workspace.Root) { DownloadStatus = 404 };
        feed.Publish(Release[..1], "A");

        AssertRefused(Push(feed), "Cannot push Kiji.Runtime.linux-arm64.1.0.0.nupkg");

        Assert.Equal([$"{Release[0]} A"], feed.Received);
    }

    [Fact]
    public void NothingIsPublishedWhenTheFeedCannotSayWhatItHas()
    {
        WriteRelease("A");
        using var feed = new PackageFeed(workspace.Root) { DownloadStatus = 503 };

        AssertRefused(Push(feed), "Cannot tell whether Kiji.Runtime.linux-arm64.1.0.0.nupkg is published: status 503");

        Assert.Empty(feed.Received);
    }

    public void Dispose() => workspace.Dispose();

    private static void AssertAccepted((int ExitCode, string Output) result) =>
        AssertExitCode(0, result);

    private static void AssertRefused((int ExitCode, string Output) result, string reason)
    {
        AssertExitCode(1, result);
        Assert.Contains(reason, ErrorLayout().Replace(result.Output, " "), StringComparison.Ordinal);
    }

    private static void AssertExitCode(int expected, (int ExitCode, string Output) result) =>
        Assert.True(result.ExitCode == expected, $"Expected exit code {expected}, got {result.ExitCode}. Output: {result.Output}");

    private (int ExitCode, string Output) CheckTag(string tag, string[] runs, string tested = "HEAD", string apiPath = "", ReleaseRun? release = null)
    {
        using var api = new GitHubApi(Git("rev-parse", tested), runs, tag, release);
        return RunScript("Assert-ReleaseTag.ps1", new() { ["GITHUB_API_URL"] = api.Url + apiPath }, "-Tag", tag);
    }

    private (int ExitCode, string Output) RunScript(string script, Dictionary<string, string> environment, params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet",
            ["pwsh", "-WorkingDirectory", workspace.Root, "-File", Path.Combine(RepositoryFiles.Root, "tools", script), .. arguments])
        {
            WorkingDirectory = RepositoryFiles.Root,
            Environment = { ["NO_COLOR"] = "1", ["no_proxy"] = "localhost" },
        };
        start.Environment.Remove("GITHUB_TOKEN");
        foreach (var (name, value) in environment)
        {
            start.Environment[name] = value;
        }

        var (exitCode, output, error) = Command.Run(start);
        return (exitCode, output + error);
    }

    private (int ExitCode, string Output) Push(PackageFeed feed) =>
        RunScript("Push-ReleasePackages.ps1", new() { ["NUGET_API_KEY"] = PackageFeed.ApiKey },
            "-Tag", "v1.0.0", "-Directory", Path.Combine(workspace.Root, "packages"), "-Source", feed.Source);

    private void CommitTwice()
    {
        Git("init", "--quiet");
        Git("commit", "--quiet", "--allow-empty", "--message", "First");
        Git("commit", "--quiet", "--allow-empty", "--message", "Second");
        Git("update-ref", "refs/remotes/origin/main", "HEAD");
    }

    private string Git(params string[] arguments)
    {
        var (exitCode, output, error) = Command.Run(new ProcessStartInfo("git",
            ["-c", "user.name=Kiji", "-c", "user.email=kiji@example.com", "-c", "commit.gpgSign=false", "-c", "tag.gpgSign=false", .. arguments])
        {
            WorkingDirectory = workspace.Root,
        });
        return exitCode == 0 ? output.Trim() : throw new InvalidOperationException($"git {arguments[0]} failed: {error}");
    }

    private void WritePackage(string package) =>
        File.WriteAllBytes(Path.Combine(workspace.Root, FileName(package) + ".nupkg"), PackageBytes(package, "A"));

    private void WriteRelease(string build)
    {
        var directory = Directory.CreateDirectory(Path.Combine(workspace.Root, "packages")).FullName;
        foreach (var package in Release)
        {
            File.WriteAllBytes(Path.Combine(directory, FileName(package) + ".nupkg"), PackageBytes(package, build));
        }

        File.WriteAllBytes(Path.Combine(directory, "Kiji.1.0.0.snupkg"), PackageBytes("Kiji 1.0.0", build));
    }

    private static string FileName(string package) => package.Replace(' ', '.');

    private static byte[] PackageBytes(string package, string build, bool signed = false)
    {
        var words = package.Split(' ');
        var (id, version) = (words[0], words[1]);
        using var bytes = new MemoryStream();
        using (var archive = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, $"{id}.nuspec", $"""
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
                  <metadata>
                    <id>{id}</id>
                    <version>{version}</version>
                  </metadata>
                </package>
                """);
            WriteEntry(archive, "build.txt", build);
            if (signed)
            {
                WriteEntry(archive, ".signature.p7s", "signature");
            }
        }

        return bytes.ToArray();
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        using var entry = new StreamWriter(archive.CreateEntry(name).Open());
        entry.Write(content);
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    [GeneratedRegex(@"[\s|]+", RegexOptions.CultureInvariant)]
    private static partial Regex ErrorLayout();

    [GeneratedRegex(@"^  (?=\w+:\r?$)", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex JobStart();

    [GeneratedRegex(@"- name: (?<name>[^\r\n]+)(?:(?!- name:)[\s\S])*?Push-ReleasePackages\.ps1", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex PushStep();

    private sealed record ReleaseRun(string Commit, string?[] PushConclusions);

    private sealed class GitHubApi : IDisposable
    {
        private readonly HttpListener listener = new();
        private readonly string commit;
        private readonly string[] runs;
        private readonly string tag;
        private readonly ReleaseRun? release;

        public GitHubApi(string commit, string[] runs, string tag, ReleaseRun? release)
        {
            this.commit = commit;
            this.runs = runs;
            this.tag = tag;
            this.release = release;
            Url = $"http://localhost:{FreePort()}";
            listener.Prefixes.Add(Url + "/");
            listener.Start();
            _ = ServeAsync();
        }

        public string Url { get; }

        public void Dispose() => listener.Close();

        private async Task ServeAsync()
        {
            while (true)
            {
                var context = await listener.GetContextAsync();
                using var response = context.Response;
                var query = context.Request.QueryString;
                object? answer = context.Request.Url!.AbsolutePath switch
                {
                    "/repos/zzzkan/kiji/actions/workflows/ci.yml/runs" => new
                    {
                        workflow_runs = runs.Where(_ => query["head_sha"] is null || query["head_sha"] == commit).Select(Run),
                    },
                    "/repos/zzzkan/kiji/actions/workflows/release.yml/runs" => new
                    {
                        workflow_runs = release is not null && query["branch"] == tag
                            ? new[] { new { id = 7, head_sha = release.Commit, html_url = "https://github.com/zzzkan/kiji/actions/runs/7" } }
                            : [],
                    },
                    "/repos/zzzkan/kiji/actions/runs/7/jobs" => new { jobs = Attempts(all: query["filter"] == "all") },
                    _ => null,
                };
                if (answer is null)
                {
                    response.StatusCode = 404;
                    continue;
                }

                response.ContentType = "application/json";
                await JsonSerializer.SerializeAsync(response.OutputStream, answer);
            }
        }

        private IEnumerable<object> Attempts(bool all)
        {
            var step = PushStep().Match(File.ReadAllText(Path.Combine(RepositoryFiles.Root, ".github/workflows/release.yml"))).Groups["name"].Value;
            var attempts = release!.PushConclusions.Select(conclusion => new
            {
                steps = new[] { new { name = "Build", conclusion = (string?)"success" }, new { name = step, conclusion } },
            });
            return all ? attempts : attempts.TakeLast(1);
        }

        private object Run(string description, int index)
        {
            var words = description.Split(' ');
            var attempt = words[0].Split('/');
            return new
            {
                head_sha = commit,
                run_number = int.Parse(attempt[0], CultureInfo.InvariantCulture),
                run_attempt = int.Parse(attempt[1], CultureInfo.InvariantCulture),
                run_started_at = $"2026-01-01T{words[1]}:00Z",
                @event = words[2],
                status = words[3],
                conclusion = words.ElementAtOrDefault(4),
                html_url = $"https://github.com/zzzkan/kiji/actions/runs/{index}",
            };
        }
    }

    private sealed class PackageFeed : IDisposable
    {
        public const string ApiKey = "key";

        private readonly HttpListener listener = new();
        private readonly string url = $"http://localhost:{FreePort()}";

        public PackageFeed(string directory)
        {
            File.WriteAllText(Path.Combine(directory, "nuget.config"), $"""
                <configuration>
                  <packageSources>
                    <clear />
                    <add key="feed" value="{Source}" allowInsecureConnections="true" />
                  </packageSources>
                </configuration>
                """);
            listener.Prefixes.Add(url + "/");
            listener.Start();
            _ = ServeAsync();
        }

        public string Source => url + "/index.json";

        public int? DownloadStatus { get; init; }

        public List<string> Received { get; } = [];

        public void Publish(IEnumerable<string> packages, string build) =>
            Received.AddRange(packages.Select(package => $"{package} {build}"));

        public void Dispose() => listener.Close();

        private async Task ServeAsync()
        {
            while (true)
            {
                var context = await listener.GetContextAsync();
                using var response = context.Response;
                var path = context.Request.Url!.AbsolutePath;
                if (path == "/index.json")
                {
                    response.ContentType = "application/json";
                    await JsonSerializer.SerializeAsync(response.OutputStream, new
                    {
                        version = "3.0.0",
                        resources = new[]
                        {
                            Resource("/download/", "PackageBaseAddress/3.0.0"),
                            Resource("/push", "PackagePublish/2.0.0"),
                            Resource("/symbols", "SymbolPackagePublish/4.9.0"),
                        },
                    });
                }
                else if (context.Request.HttpMethod == "PUT" && context.Request.Headers["X-NuGet-ApiKey"] != ApiKey)
                {
                    response.StatusCode = 403;
                }
                else if (context.Request.HttpMethod == "PUT")
                {
                    response.StatusCode = Receive(await ReadPackageAsync(context.Request), path.StartsWith("/symbols", StringComparison.Ordinal));
                }
                else
                {
                    await DownloadAsync(path, response);
                }
            }
        }

        private Dictionary<string, string> Resource(string path, string type) =>
            new() { ["@id"] = url + path, ["@type"] = type };

        private int Receive((string Package, string Build) pushed, bool symbols)
        {
            if (!symbols && Received.Any(package => package.StartsWith(pushed.Package + " ", StringComparison.Ordinal)))
            {
                return 409;
            }

            Received.Add($"{pushed.Package} {(symbols ? "symbols" : pushed.Build)}");
            return 201;
        }

        private async Task DownloadAsync(string path, HttpListenerResponse response)
        {
            var words = Received.Select(package => package.Split(' ')).FirstOrDefault(words =>
            {
                var (id, version) = (words[0].ToLowerInvariant(), words[1]);
                return path == $"/download/{id}/{version}/{id}.{version}.nupkg";
            });
            response.StatusCode = DownloadStatus ?? (words is null ? 404 : 200);
            if (response.StatusCode == 200)
            {
                await response.OutputStream.WriteAsync(PackageBytes($"{words![0]} {words[1]}", words[2], signed: true));
            }
        }

        private static async Task<(string Package, string Build)> ReadPackageAsync(HttpListenerRequest request)
        {
            using var body = new MemoryStream();
            await request.InputStream.CopyToAsync(body);
            var bytes = body.ToArray();
            var start = bytes.AsSpan().IndexOf("PK\u0003\u0004"u8);
            var end = bytes.AsSpan().LastIndexOf("PK\u0005\u0006"u8) + 22;
            using var archive = new ZipArchive(new MemoryStream(bytes[start..end]));
            var id = Path.GetFileNameWithoutExtension(archive.Entries.Single(entry => entry.Name.EndsWith(".nuspec", StringComparison.Ordinal)).Name);
            using var build = new StreamReader(archive.GetEntry("build.txt")!.Open());
            return ($"{id} 1.0.0", await build.ReadToEndAsync());
        }
    }
}
