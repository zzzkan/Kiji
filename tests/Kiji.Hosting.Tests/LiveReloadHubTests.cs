using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using Xunit;

namespace Kiji.Hosting.Tests;

public sealed class LiveReloadHubTests
{
    private static async Task<(WebSocket Client, WebSocket Server)> ConnectAsync(CancellationToken cancellationToken)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient();
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, cancellationToken);
        var server = await listener.AcceptTcpClientAsync(cancellationToken);
        return (WebSocket.CreateFromStream(client.GetStream(), false, null, Timeout.InfiniteTimeSpan),
            WebSocket.CreateFromStream(server.GetStream(), true, null, Timeout.InfiniteTimeSpan));
    }

    private static async Task<string> ReceiveAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[256];
        var message = await socket.ReceiveAsync(buffer, cancellationToken);
        Assert.Equal(WebSocketMessageType.Text, message.MessageType);
        Assert.True(message.EndOfMessage);
        return Encoding.UTF8.GetString(buffer, 0, message.Count);
    }

    [Fact]
    public async Task BroadcastReloadAsync_FailedAcceptanceDoesNotBlockLaterBroadcasts()
    {
        var hub = new LiveReloadHub();
        var failure = new WebSocketException("Handshake failed.");
        var actual = await Assert.ThrowsAsync<WebSocketException>(() =>
            hub.HandleClientAsync(() => Task.FromException<WebSocket>(failure), CancellationToken.None));

        Assert.Same(failure, actual);
        Assert.Equal(0, await hub.BroadcastReloadAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public async Task ReportDiagnosticsAsync_ReachesPagesOpenedLaterUntilCleared()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var hub = new LiveReloadHub();
        List<WebSocket> clients = [];
        List<Task> handlers = [];
        async Task<WebSocket> OpenPageAsync()
        {
            var (client, server) = await ConnectAsync(timeout.Token);
            clients.Add(client);
            handlers.Add(hub.HandleClientAsync(() => Task.FromResult(server), timeout.Token));
            return client;
        }

        try
        {
            Assert.Equal(0, await hub.ReportDiagnosticsAsync(["Home.razor(1,1): error CS0103: x"], timeout.Token));
            var opened = await OpenPageAsync();
            Assert.Equal("""["Home.razor(1,1): error CS0103: x"]""", await ReceiveAsync(opened, timeout.Token));
            Assert.Equal(1, await hub.ReportDiagnosticsAsync([], timeout.Token));
            Assert.Equal("[]", await ReceiveAsync(opened, timeout.Token));

            var reloaded = await OpenPageAsync();
            Assert.Equal(0, await hub.ReportDiagnosticsAsync([], timeout.Token));
            Assert.Equal(2, await hub.BroadcastReloadAsync(timeout.Token));
            Assert.Equal("reload", await ReceiveAsync(reloaded, timeout.Token));
        }
        finally
        {
            await timeout.CancelAsync();
            await Task.WhenAll(handlers);
            clients.ForEach(static client => client.Dispose());
        }
    }

    [Fact]
    public async Task BroadcastReloadAsync_WaitsForAcceptingClientToBeRegistered()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var (client, server) = await ConnectAsync(timeout.Token);
        var hub = new LiveReloadHub();
        var accepted = new TaskCompletionSource<WebSocket>(TaskCreationOptions.RunContinuationsAsynchronously);

        var handling = hub.HandleClientAsync(() => accepted.Task, timeout.Token);
        var broadcast = hub.BroadcastReloadAsync(timeout.Token);
        var waitedForRegistration = !broadcast.IsCompleted;
        accepted.SetResult(server);

        try
        {
            Assert.True(waitedForRegistration);
            Assert.Equal(1, await broadcast.WaitAsync(timeout.Token));
            Assert.Equal("reload", await ReceiveAsync(client, timeout.Token));
            await client.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", timeout.Token);
            await handling.WaitAsync(timeout.Token);
            Assert.Equal(0, await hub.BroadcastReloadAsync(timeout.Token));
        }
        finally
        {
            await timeout.CancelAsync();
            await handling;
            client.Dispose();
        }
    }
}
