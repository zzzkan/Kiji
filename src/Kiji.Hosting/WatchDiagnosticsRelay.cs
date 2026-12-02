using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;

namespace Kiji.Hosting;

internal static class WatchDiagnosticsRelay
{
    internal const string ProviderKey = "ASPNETCORE_AUTO_RELOAD_PROVIDER_ADDRESS";
    internal const string EndpointKey = "ASPNETCORE_AUTO_RELOAD_WS_ENDPOINT";
    internal const string ServerKeyKey = "ASPNETCORE_AUTO_RELOAD_WS_KEY";

    internal static async Task RunAsync(
        string? provider,
        string? endpoints,
        string? serverKey,
        Func<string[], Task> report,
        CancellationToken cancellationToken)
    {
        Uri? endpoint;
        var awaitingInitialization = !string.IsNullOrEmpty(provider);
        if (awaitingInitialization)
        {
            if (!Uri.TryCreate(provider, UriKind.Absolute, out var address) || !address.IsLoopback || address.Scheme != Uri.UriSchemeHttp)
            {
                return;
            }
            endpoint = new UriBuilder(address) { Scheme = "ws", Path = "/_framework/dotnet-browser-tools/connect" }.Uri;
            serverKey = AppContext.GetData("Kiji.WatchProviderKey") as string;
        }
        else
        {
            Uri.TryCreate(endpoints?.Split(',')[0], UriKind.Absolute, out endpoint);
        }
        if (endpoint is null || string.IsNullOrEmpty(serverKey))
        {
            return;
        }

        try
        {
            using var socket = new ClientWebSocket();
            var challenge = RandomNumberGenerator.GetBytes(32);
            using (var rsa = RSA.Create())
            {
                rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(serverKey), out _);
                var secret = rsa.Encrypt(challenge, RSAEncryptionPadding.OaepSHA256);
                socket.Options.AddSubProtocol(Uri.EscapeDataString(Convert.ToBase64String(secret)));
            }
            socket.Options.SetRequestHeader("Origin", "http://localhost");
            await socket.ConnectAsync(endpoint, cancellationToken);

            var buffer = new byte[16 * 1024];
            using var message = new MemoryStream();
            while (true)
            {
                var result = await socket.ReceiveAsync(buffer, cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                message.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage)
                {
                    continue;
                }

                using var json = JsonDocument.Parse(message.GetBuffer().AsMemory(0, (int)message.Length));
                var root = json.RootElement;
                message.SetLength(0);
                if (awaitingInitialization)
                {
                    if (!root.GetProperty("type").ValueEquals("InitializeSession")
                        || !root.GetProperty("sharedSecret").ValueEquals(Convert.ToBase64String(challenge)))
                    {
                        return;
                    }
                    await socket.SendAsync("""{"success":true,"log":[]}"""u8.ToArray(), WebSocketMessageType.Text, true, cancellationToken);
                    awaitingInitialization = false;
                    continue;
                }
                var diagnostics = ReadDiagnostics(root);
                if (diagnostics is not null)
                {
                    await report(diagnostics);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is WebSocketException or JsonException
            or FormatException or CryptographicException or InvalidOperationException or KeyNotFoundException)
        {
        }
    }

    private static string[]? ReadDiagnostics(JsonElement root)
    {
        if (!root.GetProperty("type").ValueEquals("ReportDiagnostics"))
        {
            return null;
        }

        return [.. root.GetProperty("diagnostics").EnumerateArray().Select(static diagnostic => diagnostic.GetString() ?? "")];
    }
}
