using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace AIUsage.Core.Models;

public sealed class RuntimeCommand
{
    public RuntimeCommand(
        string fileName,
        IReadOnlyDictionary<string, string> environment)
        : this(fileName, string.Empty, environment)
    {
    }

    public RuntimeCommand(
        string fileName,
        string arguments,
        IReadOnlyDictionary<string, string> environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(environment);

        FileName = fileName;
        Arguments = arguments;
        Environment = new ReadOnlyDictionary<string, string>(
            new Dictionary<string, string>(environment, StringComparer.Ordinal));
    }

    public string FileName { get; }

    public string Arguments { get; }

    public IReadOnlyDictionary<string, string> Environment { get; }
}
