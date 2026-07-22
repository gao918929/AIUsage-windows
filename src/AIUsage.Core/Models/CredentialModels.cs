using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace AIUsage.Core.Models;

public sealed class StoredCredential
{
    private static readonly IReadOnlyDictionary<string, string> EmptyMetadata =
        new ReadOnlyDictionary<string, string>(
            new Dictionary<string, string>(StringComparer.Ordinal));

    private readonly byte[] _secret;
    private readonly IReadOnlyDictionary<string, string> _metadata = EmptyMetadata;

    public StoredCredential(
        string id,
        string providerId,
        string accountLabel,
        byte[] secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountLabel);
        ArgumentNullException.ThrowIfNull(secret);

        Id = id;
        ProviderId = providerId;
        AccountLabel = accountLabel;
        _secret = secret.ToArray();
    }

    public string Id { get; }

    public string ProviderId { get; }

    public string AccountLabel { get; }

    public byte[] Secret => _secret.ToArray();

    public string SecretKind { get; init; } = "token";

    public string? DisplayName { get; init; }

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? LastUsedAt { get; init; }

    public IReadOnlyDictionary<string, string> Metadata
    {
        get => _metadata;
        init => _metadata = value is null
            ? EmptyMetadata
            : new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(value, StringComparer.Ordinal));
    }
}
