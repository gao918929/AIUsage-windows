namespace AIUsage.Core.Models;

public sealed record WindowsFeatureMetric(
    string Label,
    string Value,
    string Description);

public sealed record WindowsFeatureWorkflow(
    string Title,
    string Detail,
    string StateText);

public sealed record WindowsFeatureResource(
    string Label,
    string Path,
    string KindText);

public sealed record WindowsFeatureContent(
    string PrimaryInsight,
    IReadOnlyList<WindowsFeatureMetric> Metrics,
    IReadOnlyList<WindowsFeatureWorkflow> Workflows,
    IReadOnlyList<WindowsFeatureResource> Resources);
