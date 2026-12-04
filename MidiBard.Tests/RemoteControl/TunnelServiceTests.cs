using ZuneCommon.RemoteControl;

namespace MidiBard.Tests.RemoteControl;

public class TunnelServiceTests
{
    [Theory]
    [InlineData("cloudflared tunnel --url http://127.0.0.1:1", "cloudflared", "tunnel --url http://127.0.0.1:1")]
    [InlineData("ngrok", "ngrok", "")]
    [InlineData("  ngrok   http 1  ", "ngrok", "http 1")]
    [InlineData("\"C:\\Program Files\\cf\\cloudflared.exe\" tunnel --url x", "C:\\Program Files\\cf\\cloudflared.exe", "tunnel --url x")]
    [InlineData("\"C:\\Program Files\\cf\\cloudflared.exe\"", "C:\\Program Files\\cf\\cloudflared.exe", "")]
    [InlineData("\"C:\\unterminated path.exe", "C:\\unterminated path.exe", "")]
    [InlineData("tool --name \"a b\"", "tool", "--name \"a b\"")]
    public void SplitCommandHandlesQuotedExecutable(string command, string binary, string arguments)
    {
        var (b, a) = TunnelService.SplitCommand(command);
        b.ShouldBe(binary);
        a.ShouldBe(arguments);
    }

    [Fact]
    public void SplitCommandReturnsEmptyForBlank()
    {
        TunnelService.SplitCommand("   ").ShouldBe((string.Empty, string.Empty));
    }
}
