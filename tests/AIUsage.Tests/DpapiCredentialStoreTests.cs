using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AIUsage.Core.Models;
using AIUsage.Core.Services;
using Xunit;

namespace AIUsage.Tests;

public class DpapiCredentialStoreTests
{
    [Fact]
    public async Task CredentialStoreProtectsSecretsAndRoundTripsMetadata()
    {
        using var temp = new TemporaryDirectory();
        var credentialsPath = System.IO.Path.Combine(temp.Path, "credentials.json");
        var store = new DpapiCredentialStore(credentialsPath);
        var credential = new StoredCredential(
            "codex-main",
            "codex",
            "primary",
            Encoding.UTF8.GetBytes("{\"token\":\"secret\"}"))
        {
            SecretKind = "json",
            DisplayName = "Primary account",
            CreatedAt = new DateTimeOffset(2026, 7, 22, 8, 0, 0, TimeSpan.Zero),
            LastUsedAt = new DateTimeOffset(2026, 7, 22, 9, 0, 0, TimeSpan.Zero),
            Metadata = new Dictionary<string, string>
            {
                ["accountId"] = "acct-123",
                ["diagnosticNote"] = "contains-secret-metadata"
            }
        };

        await store.SaveAsync(new[] { credential }, CancellationToken.None);

        var raw = await File.ReadAllTextAsync(credentialsPath);
        var loaded = await store.LoadAsync(CancellationToken.None);

        Assert.DoesNotContain("secret", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("contains-secret-metadata", raw, StringComparison.Ordinal);
        Assert.Single(loaded);

        var restored = loaded[0];
        Assert.Equal(credential.Id, restored.Id);
        Assert.Equal(credential.ProviderId, restored.ProviderId);
        Assert.Equal(credential.AccountLabel, restored.AccountLabel);
        Assert.Equal(credential.SecretKind, restored.SecretKind);
        Assert.Equal(credential.DisplayName, restored.DisplayName);
        Assert.Equal(credential.CreatedAt, restored.CreatedAt);
        Assert.Equal(credential.LastUsedAt, restored.LastUsedAt);
        Assert.Equal(credential.Metadata["accountId"], restored.Metadata["accountId"]);
        Assert.Equal(credential.Metadata["diagnosticNote"], restored.Metadata["diagnosticNote"]);
        Assert.Equal("{\"token\":\"secret\"}", Encoding.UTF8.GetString(restored.Secret));
    }
}
