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
        string upstreamBaseUrl,
        bool allowLan = false,
        string? bindHost = null)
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

        var effectiveBindHost = string.IsNullOrWhiteSpace(bindHost)
            ? allowLan ? "0.0.0.0" : "127.0.0.1"
            : bindHost.Trim();

        if (!allowLan && !IsLoopbackHost(effectiveBindHost))
        {
            throw new ArgumentException(
                "Non-loopback bindings require explicit LAN opt-in.",
                nameof(bindHost));
        }

        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PROXY_TARGET"] = ToEnvironmentValue(target),
            ["PORT"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["UPSTREAM_BASE_URL"] = upstreamBaseUrl,
            ["BIND_HOST"] = effectiveBindHost,
            ["LAN_MODE"] = allowLan ? "opt-in" : "disabled"
        };

        return new RuntimeCommand(executablePath, environment);
    }

    private static bool IsLoopbackHost(string host) =>
        string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase);

    private static string ToEnvironmentValue(ProxyTarget target) =>
        target switch
        {
            ProxyTarget.Codex => "codex",
            ProxyTarget.Claude => "claude",
            ProxyTarget.OpenCode => "opencode",
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, "Unsupported proxy target.")
        };
}
