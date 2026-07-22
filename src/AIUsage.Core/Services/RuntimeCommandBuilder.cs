using System;
using System.Collections.Generic;
using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

public static class RuntimeCommandBuilder
{
    public static RuntimeCommand ForQuotaServer(
        string executablePath,
        ProxyTarget target,
        int port,
        string upstreamBaseUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(upstreamBaseUrl);

        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(
                nameof(port),
                port,
                "Port must be between 1 and 65535.");
        }

        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PROXY_TARGET"] = ToEnvironmentValue(target),
            ["PORT"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["UPSTREAM_BASE_URL"] = upstreamBaseUrl
        };

        return new RuntimeCommand(executablePath, environment);
    }

    private static string ToEnvironmentValue(ProxyTarget target) =>
        target switch
        {
            ProxyTarget.Codex => "codex",
            ProxyTarget.Claude => "claude",
            ProxyTarget.OpenCode => "opencode",
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Unsupported proxy target.")
        };
}
