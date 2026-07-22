namespace AIUsage.Core.Models;

public enum WindowsFeatureActionKind
{
    Refresh,
    OpenDirectory,
    OpenFile,
    SaveSettings,
    CopyDiagnostics
}

public sealed record WindowsPathCheck(
    string Label,
    string Path,
    bool Exists,
    bool IsDirectory,
    bool IsRequired)
{
    public string StateText => Exists
        ? "已找到"
        : IsRequired ? "未找到" : "可选";
}

public sealed record WindowsFeatureAction(
    string Label,
    string Description,
    WindowsFeatureActionKind Kind,
    string? TargetPath = null,
    bool IsDirectory = false,
    bool CanCreate = false);

public sealed record WindowsFeatureStatus(
    AppSectionId Section,
    string Title,
    string Description,
    string Summary,
    bool IsReady,
    IReadOnlyList<WindowsPathCheck> PathChecks,
    IReadOnlyList<WindowsFeatureAction> Actions)
{
    public string ReadyText => IsReady ? "可用" : "需要配置";
}
