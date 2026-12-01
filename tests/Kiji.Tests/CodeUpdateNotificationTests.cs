using System.Net.WebSockets;
using System.Text;
using Kiji.Paths;
using Xunit;

namespace Kiji.Tests;

[CollectionDefinition(DisableParallelization = true)]
[Collection<CodeUpdateNotificationTests>]
public sealed class CodeUpdateNotificationTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    [Fact]
    public async Task Serve_CodeUpdateNotificationBroadcastsReload()
    {
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(_root.FullName), outputPath: null);
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        await using var app = builder.BuildSite();
        var (server, web) = await app.StartDevServerAsync(TestUrls.EphemeralPort, CancellationToken.None);
        await using (server)
        {
            using var socket = new ClientWebSocket();
            var wsUri = new UriBuilder(web.Urls.First()) { Scheme = "ws", Path = "/_kiji/reload" }.Uri;
            await socket.ConnectAsync(wsUri, CancellationToken.None);

            await DevServer.NotifyCodeUpdated();

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var buffer = new byte[64];
            var result = await socket.ReceiveAsync(buffer, timeout.Token);
            Assert.Equal("reload", Encoding.UTF8.GetString(buffer, 0, result.Count));
        }
    }

    public void Dispose() => _root.Delete(recursive: true);
}
