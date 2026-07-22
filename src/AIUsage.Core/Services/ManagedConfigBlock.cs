using System;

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
