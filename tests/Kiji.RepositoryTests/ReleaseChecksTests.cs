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
    [InlineData("is completed failure", "11/1 11:00 push completed failure", "10/2 12:00 push completed success")]
    public void TagWithoutPassingCiIsRefused(string reason, params string[] runs)
    {
        CommitTwice();
        Git("tag", "v1.0.0");

        AssertRefused(CheckTag("v1.0.0", runs), reason);
    }

    [Fact]
    public void TagIsRefusedWhenGitHubCannotSayWhetherCiPassed()
    {
        CommitTwice();
        Git("tag", "v1.0.0");

        AssertRefused(CheckTag("v1.0.0", [Passed], apiPath: "/unavailable"), "404 (Not Found)");
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData("Kiji.Runtime.win-x64 1.0.0", "Kiji.Runtime.win-x64 1.0.1", "unexpected Kiji.Runtime.win-x64 1.0.1")]
    [InlineData("Kiji.Runtime.win-x64 1.0.0", null, "missing Kiji.Runtime.win-x64 1.0.0")]
    [InlineData(null, "Kiji.Runtime.linux-musl-x64 1.0.0", "unexpected Kiji.Runtime.linux-musl-x64 1.0.0")]
    public void PackagesMustBeExactlyThoseOfTheTag(string? removed, string? added, string? refusal)
    {
        string[] release =
        [
            "Kiji 1.0.0",
            "Kiji.Runtime.linux-arm64 1.0.0",
            "Kiji.Runtime.linux-x64 1.0.0",
            "Kiji.Runtime.osx-arm64 1.0.0",
            "Kiji.Runtime.osx-x64 1.0.0",
            "Kiji.Runtime.win-arm64 1.0.0",
            "Kiji.Runtime.win-x64 1.0.0",
        ];
        foreach (var package in release.Where(package => package != removed).Concat(added is null ? [] : [added]))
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

    public void Dispose() => workspace.Dispose();

    private static void AssertAccepted((int ExitCode, string Output) result) =>
        Assert.True(result.ExitCode == 0, result.Output);

    private static void AssertRefused((int ExitCode, string Output) result, string reason)
    {
        Assert.Equal(1, result.ExitCode);
        Assert.Contains(reason, ErrorLayout().Replace(result.Output, " "), StringComparison.Ordinal);
    }

    private (int ExitCode, string Output) CheckTag(string tag, string[] runs, string tested = "HEAD", string apiPath = "")
    {
        using var api = new GitHubApi(Git("rev-parse", tested), runs);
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

    private void WritePackage(string package)
    {
        var words = package.Split(' ');
        var (id, version) = (words[0], words[1]);
        using var archive = ZipFile.Open(Path.Combine(workspace.Root, $"{id}.{version}.nupkg"), ZipArchiveMode.Create);
        using var nuspec = new StreamWriter(archive.CreateEntry($"{id}.nuspec").Open());
        nuspec.Write($"""
            <?xml version="1.0" encoding="utf-8"?>
            <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
              <metadata>
                <id>{id}</id>
                <version>{version}</version>
              </metadata>
            </package>
            """);
    }

    [GeneratedRegex(@"[\s|]+", RegexOptions.CultureInvariant)]
    private static partial Regex ErrorLayout();

    private sealed class GitHubApi : IDisposable
    {
        private readonly HttpListener listener = new();
        private readonly string commit;
        private readonly string[] runs;

        public GitHubApi(string commit, string[] runs)
        {
            this.commit = commit;
            this.runs = runs;
            Url = $"http://localhost:{FreePort()}";
            listener.Prefixes.Add(Url + "/");
            listener.Start();
            _ = ServeAsync();
        }

        public string Url { get; }

        public void Dispose() => listener.Close();

        private static int FreePort()
        {
            using var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            return ((IPEndPoint)probe.LocalEndpoint).Port;
        }

        private async Task ServeAsync()
        {
            while (true)
            {
                var context = await listener.GetContextAsync();
                using var response = context.Response;
                if (context.Request.Url!.AbsolutePath != "/repos/zzzkan/kiji/actions/workflows/ci.yml/runs")
                {
                    response.StatusCode = 404;
                    continue;
                }

                var requested = context.Request.QueryString["head_sha"];
                response.ContentType = "application/json";
                await JsonSerializer.SerializeAsync(response.OutputStream, new
                {
                    workflow_runs = runs.Where(_ => requested is null || requested == commit).Select(Run),
                });
            }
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
}
