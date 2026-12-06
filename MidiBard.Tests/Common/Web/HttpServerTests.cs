using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

using Shouldly;

using ZuneCommon.Web;
using ZuneCommon.Web.WebSockets;

namespace MidiBard.Tests.Common.Web;

/// <summary>ZuneCommon.Web: router, auth, headers and WebSocket upgrade over a real socket.</summary>
public class HttpServerTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task RoutesInOrderAndAuthorizesBeforeTheHandler()
    {
        var calls = 0;
        var auth = new BearerTokenAuthorizer(() => "secret");
        var router = new HttpRouter()
            .MapGet("/public", _ => Task.FromResult(HttpResponse.Ok(new { value = 1 })))
            .MapPrefix("/api/", _ =>
            {
                calls++;
                return Task.FromResult(HttpResponse.NoContent());
            }, auth);

        using var server = StartServer(router);
        using var client = CreateClient(server);

        (await client.GetAsync("/public")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var denied = await client.GetAsync("/api/anything");
        denied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using (var json = JsonDocument.Parse(await denied.Content.ReadAsStringAsync()))
            json.RootElement.GetProperty("code").GetString().ShouldBe("unauthorized");
        calls.ShouldBe(0);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret");
        (await client.GetAsync("/api/anything")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        calls.ShouldBe(1);

        (await client.GetAsync("/missing")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task HandlerErrorsBecomeJsonErrors()
    {
        var router = new HttpRouter()
            .MapPost("/http", _ => throw new HttpException(409, "conflict", "Busy."))
            .MapPost("/json", request => Task.FromResult(HttpResponse.Ok(request.ReadJson<Dictionary<string, int>>())))
            .MapPost("/crash", _ => throw new InvalidOperationException("boom"));

        using var server = StartServer(router);
        using var client = CreateClient(server);

        var conflict = await client.PostAsync("/http", null);
        ((int)conflict.StatusCode).ShouldBe(409);
        using (var json = JsonDocument.Parse(await conflict.Content.ReadAsStringAsync()))
        {
            json.RootElement.GetProperty("code").GetString().ShouldBe("conflict");
            json.RootElement.GetProperty("message").GetString().ShouldBe("Busy.");
        }

        (await client.PostAsync("/json", new StringContent("{not json"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.PostAsync("/json", new StringContent(""))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.PostAsync("/json", new StringContent("""{"a":2}"""))).StatusCode.ShouldBe(HttpStatusCode.OK);

        var crash = await client.PostAsync("/crash", null);
        crash.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        (await crash.Content.ReadAsStringAsync()).ShouldNotContain("boom");
    }

    [Fact]
    public async Task ResponseHeadersOverrideDefaultsAndRejectLineBreaks()
    {
        var router = new HttpRouter()
            .MapGet("/default", _ => Task.FromResult(HttpResponse.NoContent()))
            .MapGet("/custom", _ => Task.FromResult(HttpResponse.NoContent()
                .WithHeader("Cache-Control", "max-age=60")
                .WithHeader("X-Injected", "a\r\nSet-Cookie: x=1")));

        using var server = StartServer(router, new Dictionary<string, string> { ["Cache-Control"] = "no-store" });
        using var client = CreateClient(server);

        var defaults = await client.GetAsync("/default");
        defaults.Headers.CacheControl!.NoStore.ShouldBeTrue();

        var custom = await client.GetAsync("/custom");
        custom.Headers.CacheControl!.MaxAge.ShouldBe(TimeSpan.FromSeconds(60));
        custom.Headers.Contains("X-Injected").ShouldBeFalse();
        custom.Headers.Contains("Set-Cookie").ShouldBeFalse();
    }

    [Fact]
    public async Task QueryParametersAreUnescaped()
    {
        string? seen = null;
        var router = new HttpRouter().MapGet("/q", request =>
        {
            seen = request.Query("name");
            return Task.FromResult(HttpResponse.NoContent());
        });

        using var server = StartServer(router);
        using var client = CreateClient(server);

        await client.GetAsync("/q?other=1&name=Momo%20Ra+Bard&name=second");
        seen.ShouldBe("Momo Ra Bard");
    }

    [Fact]
    public async Task WebSocketRouteEchoesAndBroadcasts()
    {
        WebSocketHub hub = null!;
        hub = new WebSocketHub((session, message) =>
        {
            if (message.IsText && message.Text == "broadcast")
                hub.BroadcastText("to-all");
            else if (message.IsText)
                session.TrySendText("echo:" + message.Text);
            else
                session.TrySendBinary(message.Data.Reverse().ToArray());
            return Task.CompletedTask;
        });
        var auth = new BearerTokenAuthorizer(() => "secret") { AllowQueryToken = true };
        var router = new HttpRouter().MapWebSocket("/ws", hub.HandleAsync, auth);

        using var server = StartServer(router);
        var url = ReconnectingWebSocketClient.BuildUrl($"http://127.0.0.1:{server.Port}", "/ws", "secret");

        using var first = new ClientWebSocket();
        using var second = new ClientWebSocket();
        await first.ConnectAsync(url, CancellationToken.None);
        await second.ConnectAsync(url, CancellationToken.None);
        await WaitUntil(() => hub.Count == 2);

        await SendText(first, "hello");
        (await ReceiveText(first)).ShouldBe("echo:hello");

        await first.SendAsync(new byte[] { 1, 2, 3 }, WebSocketMessageType.Binary, true, CancellationToken.None);
        var buffer = new byte[16];
        var result = await first.ReceiveAsync(buffer, new CancellationTokenSource(Timeout).Token);
        result.MessageType.ShouldBe(WebSocketMessageType.Binary);
        buffer[..result.Count].ShouldBe(new byte[] { 3, 2, 1 });

        await SendText(second, "broadcast");
        (await ReceiveText(first)).ShouldBe("to-all");
        (await ReceiveText(second)).ShouldBe("to-all");

        await first.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
        first.State.ShouldBe(WebSocketState.Closed);
        await WaitUntil(() => hub.Count == 1);
    }

    [Fact]
    public async Task WebSocketRouteChecksTokenAndUpgrade()
    {
        var hub = new WebSocketHub((_, _) => Task.CompletedTask);
        var auth = new BearerTokenAuthorizer(() => "secret") { AllowQueryToken = true };
        var router = new HttpRouter().MapWebSocket("/ws", hub.HandleAsync, auth);

        using var server = StartServer(router);

        using var socket = new ClientWebSocket();
        var wrongToken = ReconnectingWebSocketClient.BuildUrl($"http://127.0.0.1:{server.Port}", "/ws", "nope");
        await Should.ThrowAsync<WebSocketException>(() => socket.ConnectAsync(wrongToken, CancellationToken.None));

        using var client = CreateClient(server);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret");
        (await client.GetAsync("/ws")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task OversizedWebSocketMessageClosesTheConnection()
    {
        var hub = new WebSocketHub((_, _) => Task.CompletedTask);
        var router = new HttpRouter().MapWebSocket("/ws", hub.HandleAsync);

        using var server = new HttpServer(router, new HttpServerOptions
        {
            WebSocket = new WebSocketSessionOptions { MaxMessageBytes = 1024 },
        });
        server.Start();

        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(ReconnectingWebSocketClient.BuildUrl($"http://127.0.0.1:{server.Port}", "/ws"), CancellationToken.None);
        await socket.SendAsync(new byte[4096], WebSocketMessageType.Binary, true, CancellationToken.None);

        var result = await socket.ReceiveAsync(new byte[64], new CancellationTokenSource(Timeout).Token);
        result.MessageType.ShouldBe(WebSocketMessageType.Close);
        socket.CloseStatus.ShouldBe(WebSocketCloseStatus.MessageTooBig);
    }

    [Fact]
    public async Task ReconnectingClientReconnectsAfterTheServerRestarts()
    {
        var received = new List<string>();
        var hub = new WebSocketHub((_, _) => Task.CompletedTask);
        hub.Connected += session => session.TrySendText("welcome");
        var router = new HttpRouter().MapWebSocket("/ws", hub.HandleAsync);

        var server = StartServer(router);
        var port = server.Port;

        using var client = new ReconnectingWebSocketClient(
            ReconnectingWebSocketClient.BuildUrl($"http://127.0.0.1:{port}", "ws"),
            (_, message) =>
            {
                lock (received)
                    received.Add(message.Text);
                return Task.CompletedTask;
            },
            new ReconnectingWebSocketClientOptions { ReconnectDelay = TimeSpan.FromMilliseconds(100) });
        client.Start();

        await WaitUntil(() => { lock (received) return received.Count == 1; });
        client.IsConnected.ShouldBeTrue();

        server.Dispose();
        await WaitUntil(() => !client.IsConnected);

        using var restarted = new HttpServer(router, new HttpServerOptions { Port = port });
        restarted.Start();
        await WaitUntil(() => { lock (received) return received.Count == 2; });
        client.IsConnected.ShouldBeTrue();
    }

    [Theory]
    [InlineData("http://127.0.0.1:3333", "/ws", "abc", "ws://127.0.0.1:3333/ws?token=abc")]
    [InlineData("https://x.trycloudflare.com/", "ws", null, "wss://x.trycloudflare.com/ws")]
    [InlineData("http://host/base/", "/ws/sync", "a b", "ws://host/base/ws/sync?token=a%20b")]
    public void BuildUrlConvertsSchemesAndAddsTheToken(string server, string path, string? token, string expected)
    {
        ReconnectingWebSocketClient.BuildUrl(server, path, token).AbsoluteUri.ShouldBe(expected);
    }

    [Fact]
    public void TokenComparisonIsExact()
    {
        BearerTokenAuthorizer.TokenEquals("abc", "abc").ShouldBeTrue();
        BearerTokenAuthorizer.TokenEquals("abc", "abcd").ShouldBeFalse();
        BearerTokenAuthorizer.TokenEquals("abd", "abc").ShouldBeFalse();
    }

    private static HttpServer StartServer(HttpRouter router, IReadOnlyDictionary<string, string>? defaultHeaders = null)
    {
        var options = defaultHeaders == null
            ? new HttpServerOptions()
            : new HttpServerOptions { DefaultHeaders = defaultHeaders };
        var server = new HttpServer(router, options);
        server.Start();
        return server;
    }

    // 127.0.0.1, not localhost: on Windows "localhost" tries ::1 first and waits ~2 s for the refused IPv6 connect
    private static HttpClient CreateClient(HttpServer server) =>
        new() { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}"), Timeout = Timeout };

    private static Task SendText(WebSocket socket, string text) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<string> ReceiveText(WebSocket socket)
    {
        var buffer = new byte[1024];
        var result = await socket.ReceiveAsync(buffer, new CancellationTokenSource(Timeout).Token);
        result.MessageType.ShouldBe(WebSocketMessageType.Text);
        return Encoding.UTF8.GetString(buffer, 0, result.Count);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Condition not met in time.");
            await Task.Delay(20);
        }
    }
}
