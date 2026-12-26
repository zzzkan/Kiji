using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;

namespace Kiji.Tests;

internal sealed class ServedSite(DevServer server, WebApplication web, SiteInfo site) : IAsyncDisposable
{
    internal DevServer Server { get; } = server;

    internal WebApplication Web { get; } = web;

    internal Uri Address { get; } = new(web.Urls.First());

    internal Uri ReloadAddress { get; } =
        new UriBuilder(web.Urls.First()) { Scheme = "ws", Path = site.BaseUrl.AbsolutePath + "_kiji/reload" }.Uri;

    internal HttpClient Client { get; } =
        new(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(web.Urls.First()) };

    internal async Task<ClientWebSocket> ConnectReloadAsync(CancellationToken token)
    {
        var socket = new ClientWebSocket();
        await socket.ConnectAsync(ReloadAddress, token);
        return socket;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Server.DisposeAsync();
    }
}
