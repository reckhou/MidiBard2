using System.Net;
using System.Net.Sockets;

using MidiBard.RemoteControl;

namespace MidiBard.Tests.RemoteControl;

public class FrameAncestorsPolicyTests
{
    [Theory]
    [InlineData("https://my-site.vercel.app", "https://my-site.vercel.app")]
    [InlineData("https://my-site.vercel.app/", "https://my-site.vercel.app")]
    [InlineData("https://My-Site.Vercel.App/some/page", "https://my-site.vercel.app")]
    [InlineData("https://my-site.vercel.app:8443", "https://my-site.vercel.app:8443")]
    [InlineData("https://*.vercel.app", "https://*.vercel.app")]
    [InlineData("http://localhost:5173", "http://localhost:5173")]
    [InlineData("http://127.0.0.1:5173", "http://127.0.0.1:5173")]
    public void ValidOriginsAreNormalized(string input, string expected)
    {
        FrameAncestorsPolicy.TryNormalizeOrigin(input, out var origin).ShouldBeTrue();
        origin.ShouldBe(expected);
    }

    [Theory]
    [InlineData("http://my-site.vercel.app")]           // plain http outside localhost
    [InlineData("my-site.vercel.app")]                  // no scheme
    [InlineData("*")]
    [InlineData("'self'")]
    [InlineData("'none'")]
    [InlineData("https://*.app")]                       // wildcard over a whole TLD
    [InlineData("http://*.localhost")]
    [InlineData("https://a.vercel.app/?x=1")]
    [InlineData("https://user:pw@a.vercel.app")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("https://a.vercel.app\r\nX-Evil: 1")]
    [InlineData("https://a.vercel.app\"")]
    [InlineData("https://sub.*.vercel.app")]
    public void InvalidOriginsAreRejected(string input)
    {
        FrameAncestorsPolicy.TryNormalizeOrigin(input, out _).ShouldBeFalse();
    }

    [Fact]
    public void BuildJoinsValidEntriesAndDropsTheRest()
    {
        var policy = FrameAncestorsPolicy.Build(
            "https://a.vercel.app, https://b.example.com\nnot-a-url; script-src *\r\nhttps://a.vercel.app");

        policy.ShouldBe("https://a.vercel.app https://b.example.com");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("garbage 'unsafe-inline'")]
    public void EmptyOrInvalidConfigurationKeepsNone(string? input)
    {
        FrameAncestorsPolicy.Build(input).ShouldBe(FrameAncestorsPolicy.None);
    }

    [Fact]
    public async Task OnlyTheRequestPageIsFrameableAndOnlyByConfiguredOrigins()
    {
        var port = GetFreePort();
        var origins = "https://my-site.vercel.app";
        using var server = new RemoteControlServer(
            new RemoteControlServerTests.FakeApi(), port, "test-token",
            requestPageEmbedOrigins: () => origins);
        server.Start();

        using var client = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}/") };

        (await FrameAncestors(client, "request")).ShouldBe("frame-ancestors https://my-site.vercel.app");
        (await FrameAncestors(client, "request/")).ShouldBe("frame-ancestors https://my-site.vercel.app");
        (await FrameAncestors(client, "")).ShouldBe("frame-ancestors 'none'");
        (await FrameAncestors(client, "requests.js")).ShouldBe("frame-ancestors 'none'");

        // Changes in the configuration apply without restarting the server.
        origins = "";
        (await FrameAncestors(client, "request")).ShouldBe("frame-ancestors 'none'");
    }

    private static async Task<string> FrameAncestors(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var csp = string.Join(";", response.Headers.GetValues("Content-Security-Policy"));
        return csp.Split(';').Select(d => d.Trim()).Single(d => d.StartsWith("frame-ancestors"));
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
