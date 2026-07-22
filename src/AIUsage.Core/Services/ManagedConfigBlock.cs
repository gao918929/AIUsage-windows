using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace AIUsage.Core.Services;

public static class ManagedConfigBlock
{
    public static string Replace(string? original, string blockId, string managedContent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blockId);
        ArgumentNullException.ThrowIfNull(managedContent);

        var source = original ?? string.Empty;
        var newline = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var beginMarker = $"# BEGIN AIUsage {blockId}";
        var endMarker = $"# END AIUsage {blockId}";
        var block = BuildBlock(beginMarker, endMarker, managedContent, newline);

        var beginIndex = source.IndexOf(beginMarker, StringComparison.Ordinal);
        if (beginIndex >= 0)
        {
            var endIndex = source.IndexOf(
                endMarker,
                beginIndex + beginMarker.Length,
                StringComparison.Ordinal);

            if (endIndex >= 0)
            {
                var replaceEnd = IncludeSingleTrailingNewline(
                    source,
                    endIndex + endMarker.Length);

                return string.Concat(
                    source.AsSpan(0, beginIndex),
                    block,
                    source.AsSpan(replaceEnd));
            }
        }

        if (source.Length == 0)
        {
            return block;
        }

        return EndsWithNewline(source)
            ? source + block
            : source + newline + block;
    }

    public static async Task ApplyWithBackupAsync(
        string configFile,
        string backupFile,
        string blockId,
        string managedContent,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(backupFile);

        var configDirectory = Path.GetDirectoryName(configFile);
        if (!string.IsNullOrWhiteSpace(configDirectory))
        {
            Directory.CreateDirectory(configDirectory);
        }

        var backupDirectory = Path.GetDirectoryName(backupFile);
        if (!string.IsNullOrWhiteSpace(backupDirectory))
        {
            Directory.CreateDirectory(backupDirectory);
        }

        if (File.Exists(configFile) && !File.Exists(backupFile))
        {
            File.Copy(configFile, backupFile);
        }

        var original = File.Exists(configFile)
            ? await File.ReadAllTextAsync(configFile, cancellationToken).ConfigureAwait(false)
            : string.Empty;

        var updated = Replace(original, blockId, managedContent);
        await File.WriteAllTextAsync(configFile, updated, cancellationToken).ConfigureAwait(false);
    }

    public static async Task<bool> RestoreFromBackupAsync(
        string configFile,
        string backupFile,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(backupFile);

        if (!File.Exists(backupFile))
        {
            return false;
        }

        var configDirectory = Path.GetDirectoryName(configFile);
        if (!string.IsNullOrWhiteSpace(configDirectory))
        {
            Directory.CreateDirectory(configDirectory);
        }

        await using (var source = new FileStream(
            backupFile,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true))
        await using (var destination = new FileStream(
            configFile,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            useAsync: true))
        {
            await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
        }

        File.Delete(backupFile);
        return true;
    }

    private static string BuildBlock(
        string beginMarker,
        string endMarker,
        string managedContent,
        string newline)
    {
        var normalizedContent = managedContent
            .ReplaceLineEndings("\n")
            .TrimEnd('\n')
            .ReplaceLineEndings(newline);

        return string.IsNullOrEmpty(normalizedContent)
            ? $"{beginMarker}{newline}{endMarker}{newline}"
            : $"{beginMarker}{newline}{normalizedContent}{newline}{endMarker}{newline}";
    }

    private static int IncludeSingleTrailingNewline(string source, int index)
    {
        if (index >= source.Length)
        {
            return index;
        }

        if (source[index] == '\r' && index + 1 < source.Length && source[index + 1] == '\n')
        {
            return index + 2;
        }

        return source[index] == '\n' ? index + 1 : index;
    }

    private static bool EndsWithNewline(string value) =>
        value.EndsWith("\n", StringComparison.Ordinal) ||
        value.EndsWith("\r", StringComparison.Ordinal);
}
