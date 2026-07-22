using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

public sealed class DpapiCredentialStore
{
    private static readonly byte[] OptionalEntropy =
        Encoding.UTF8.GetBytes("AIUsage.Core.DpapiCredentialStore.v1");

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _credentialsFile;

    public DpapiCredentialStore(string credentialsFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(credentialsFile);
        _credentialsFile = credentialsFile;
    }

    public async Task<IReadOnlyList<StoredCredential>> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_credentialsFile))
        {
            return Array.Empty<StoredCredential>();
        }

        await using var stream = new FileStream(
            _credentialsFile,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true);

        var file = await JsonSerializer.DeserializeAsync<CredentialFile>(
            stream,
            JsonOptions,
            cancellationToken).ConfigureAwait(false);

        if (file?.Credentials is null || file.Credentials.Count == 0)
        {
            return Array.Empty<StoredCredential>();
        }

        var credentials = new List<StoredCredential>(file.Credentials.Count);
        foreach (var item in file.Credentials)
        {
            var protectedBytes = Convert.FromHexString(item.Payload);
            var secret = ProtectedData.Unprotect(
                protectedBytes,
                OptionalEntropy,
                DataProtectionScope.CurrentUser);

            credentials.Add(
                new StoredCredential(
                    item.Id,
                    item.ProviderId,
                    item.AccountLabel,
                    secret)
                {
                    SecretKind = item.Kind,
                    DisplayName = item.DisplayName,
                    CreatedAt = item.CreatedAt,
                    LastUsedAt = item.LastUsedAt,
                    Metadata = item.Metadata ?? new Dictionary<string, string>(StringComparer.Ordinal)
                });
        }

        return credentials;
    }

    public async Task SaveAsync(
        IEnumerable<StoredCredential> credentials,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(credentials);

        var records = new List<ProtectedCredentialRecord>();
        foreach (var credential in credentials)
        {
            ArgumentNullException.ThrowIfNull(credential);

            var protectedBytes = ProtectedData.Protect(
                credential.Secret,
                OptionalEntropy,
                DataProtectionScope.CurrentUser);

            records.Add(
                new ProtectedCredentialRecord(
                    credential.Id,
                    credential.ProviderId,
                    credential.AccountLabel,
                    credential.SecretKind,
                    credential.DisplayName,
                    credential.CreatedAt,
                    credential.LastUsedAt,
                    new Dictionary<string, string>(credential.Metadata, StringComparer.Ordinal),
                    Convert.ToHexString(protectedBytes)));
        }

        var directory = Path.GetDirectoryName(_credentialsFile);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(new CredentialFile(records), JsonOptions)
            .ReplaceLineEndings(Environment.NewLine);

        await File.WriteAllTextAsync(
            _credentialsFile,
            json,
            cancellationToken).ConfigureAwait(false);
    }

    private sealed record CredentialFile(List<ProtectedCredentialRecord> Credentials);

    private sealed record ProtectedCredentialRecord(
        string Id,
        string ProviderId,
        string AccountLabel,
        string Kind,
        string? DisplayName,
        DateTimeOffset CreatedAt,
        DateTimeOffset? LastUsedAt,
        Dictionary<string, string>? Metadata,
        string Payload);
}
