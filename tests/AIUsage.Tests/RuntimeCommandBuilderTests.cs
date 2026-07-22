namespace AIUsage.Tests;

public class RuntimeCommandBuilderTests
{
    [Fact]
    public void RuntimeCommandBuilderCreatesLoopbackProxyEnvironment()
    {
        var command = RuntimeCommandBuilder.ForQuotaServer(
            executablePath: @"C:\AIUsage\QuotaServer.exe",
            target: ProxyTarget.Codex,
            port: 4318,
            upstreamBaseUrl: "https://api.example.com");

        Assert.Equal(@"C:\AIUsage\QuotaServer.exe", command.FileName);
        Assert.Contains(command.Environment, pair => pair.Key == "PROXY_TARGET" && pair.Value == "codex");
        Assert.Contains(command.Environment, pair => pair.Key == "PORT" && pair.Value == "4318");
        Assert.Contains(command.Environment, pair => pair.Key == "UPSTREAM_BASE_URL" && pair.Value == "https://api.example.com");
        Assert.Contains(command.Environment, pair => pair.Key == "BIND_HOST" && pair.Value == "127.0.0.1");
        Assert.Contains(command.Environment, pair => pair.Key == "LAN_MODE" && pair.Value == "disabled");
    }

    [Fact]
    public void RuntimeCommandBuilderRequiresLanModeForNonLoopbackBinding()
    {
        var command = RuntimeCommandBuilder.ForQuotaServer(
            executablePath: @"C:\AIUsage\QuotaServer.exe",
            target: ProxyTarget.Claude,
            port: 4319,
            upstreamBaseUrl: "https://api.example.com",
            allowLan: true,
            bindHost: "0.0.0.0");

        Assert.Contains(command.Environment, pair => pair.Key == "PROXY_TARGET" && pair.Value == "claude");
        Assert.Contains(command.Environment, pair => pair.Key == "BIND_HOST" && pair.Value == "0.0.0.0");
        Assert.Contains(command.Environment, pair => pair.Key == "LAN_MODE" && pair.Value == "opt-in");
    }

    [Fact]
    public void RuntimeCommandBuilderRejectsInvalidPorts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RuntimeCommandBuilder.ForQuotaServer(
                executablePath: @"C:\AIUsage\QuotaServer.exe",
                target: ProxyTarget.Codex,
                port: 0,
                upstreamBaseUrl: "https://api.example.com"));
    }
}
