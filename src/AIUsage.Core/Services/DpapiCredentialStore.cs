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
            var unprotectedBytes = ProtectedData.Unprotect(
                protectedBytes,
                OptionalEntropy,
                DataProtectionScope.CurrentUser);
            var payload = UnpackPayload(unprotectedBytes, item.Metadata);

            credentials.Add(
                new StoredCredential(
                    item.Id,
                    item.ProviderId,
                    item.AccountLabel,
                    payload.Secret)
                {
                    SecretKind = item.Kind,
                    DisplayName = item.DisplayName,
                    CreatedAt = item.CreatedAt,
                    LastUsedAt = item.LastUsedAt,
                    Metadata = payload.Metadata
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

            var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(
                new ProtectedCredentialPayload(
                    credential.Secret,
                    new Dictionary<string, string>(credential.Metadata, StringComparer.Ordinal)),
                JsonOptions);

            var protectedBytes = ProtectedData.Protect(
                payloadBytes,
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
                    null,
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

    private static ProtectedCredentialPayload UnpackPayload(
        byte[] unprotectedBytes,
        Dictionary<string, string>? legacyMetadata)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<ProtectedCredentialPayload>(
                unprotectedBytes,
                JsonOptions);

            if (payload?.Secret is not null)
            {
                return payload with
                {
                    Metadata = payload.Metadata ?? EmptyMetadata()
                };
            }
        }
        catch (JsonException)
        {
            // Older files stored only the raw secret in the protected payload.
        }

        return new ProtectedCredentialPayload(
            unprotectedBytes,
            legacyMetadata is null
                ? EmptyMetadata()
                : new Dictionary<string, string>(legacyMetadata, StringComparer.Ordinal));
    }

    private static Dictionary<string, string> EmptyMetadata() =>
        new(StringComparer.Ordinal);

    private sealed record CredentialFile(List<ProtectedCredentialRecord> Credentials);

    private sealed record ProtectedCredentialPayload(
        byte[] Secret,
        Dictionary<string, string> Metadata);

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
