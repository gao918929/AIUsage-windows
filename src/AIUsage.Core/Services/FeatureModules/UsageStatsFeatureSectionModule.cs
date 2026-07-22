using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

internal sealed class UsageStatsFeatureSectionModule : IFeatureSectionModule
{
    public AppSectionId Section => AppSectionId.UsageStats;

    public WindowsFeatureContent Create(WindowsFeatureStatus status, WindowsAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(paths);

        var usageArchiveCheck = FindUsageArchiveCheck(status, paths);
        var logsCheck = FindLogsCheck(status, paths);
        var sourceCount = CountFound(usageArchiveCheck, logsCheck);
        var canCopyDiagnostics = status.Actions.Any(action => action.Kind == WindowsFeatureActionKind.CopyDiagnostics);
        var canOpenDirectory = status.Actions.Any(action => action.Kind == WindowsFeatureActionKind.OpenDirectory);

        return new WindowsFeatureContent(
            BuildPrimaryInsight(usageArchiveCheck, logsCheck),
            new[]
            {
                new WindowsFeatureMetric(
                    "用量归档 usage-archive",
                    StateTextFor(usageArchiveCheck),
                    $"检测 {usageArchiveCheck?.Path ?? paths.UsageArchiveDirectory}，用于汇总本机订阅、代理和直连工具产生的用量记录。"),
                new WindowsFeatureMetric(
                    "运行日志 logs",
                    StateTextFor(logsCheck),
                    $"检测 {logsCheck?.Path ?? paths.LogsDirectory}，用于排查刷新、归档写入、代理转发和成本统计异常。"),
                new WindowsFeatureMetric(
                    "来源覆盖",
                    $"{sourceCount}/2",
                    "用量归档目录与日志目录的发现数量，帮助判断统计来源是否完整。"),
                new WindowsFeatureMetric(
                    "诊断信息",
                    canCopyDiagnostics ? "可导出" : "需刷新",
                    "汇总 usage-archive、logs 和路径检测状态，便于定位本地用量统计来源。")
            },
            new[]
            {
                new WindowsFeatureWorkflow(
                    "刷新归档",
                    $"重新扫描 {usageArchiveCheck?.Path ?? paths.UsageArchiveDirectory}，同步本地用量归档的最新可用状态。",
                    usageArchiveCheck?.Exists == true ? "可刷新" : "待生成"),
                new WindowsFeatureWorkflow(
                    "打开日志",
                    $"查看 {logsCheck?.Path ?? paths.LogsDirectory} 中的刷新记录、代理日志和错误信息，核对统计任务是否正常运行。",
                    logsCheck?.Exists == true ? "可查看" : canOpenDirectory ? "可定位" : "待生成"),
                new WindowsFeatureWorkflow(
                    "核对统计来源",
                    "对照 usage-archive 与 logs 的检测结果，区分代理用量、直连工具用量和本机刷新失败导致的数据缺口。",
                    sourceCount == 2 ? "来源完整" : sourceCount == 1 ? "部分可核对" : "需刷新"),
                new WindowsFeatureWorkflow(
                    "导出诊断",
                    "复制用量归档目录、日志目录、扫描状态和页面操作清单，用于排查统计缺失、成本不一致或路径迁移问题。",
                    canCopyDiagnostics ? "可执行" : "需刷新")
            },
            status.PathChecks
                .Select(check => new WindowsFeatureResource(check.Label, check.Path, ResourceKindText(check)))
                .ToArray());
    }

    private static WindowsPathCheck? FindUsageArchiveCheck(WindowsFeatureStatus status, WindowsAppPaths paths) =>
        status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            string.Equals(check.Path, paths.UsageArchiveDirectory, StringComparison.OrdinalIgnoreCase))
        ?? status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            (check.Label.Contains("用量归档", StringComparison.OrdinalIgnoreCase) ||
             check.Path.Contains("usage-archive", StringComparison.OrdinalIgnoreCase)));

    private static WindowsPathCheck? FindLogsCheck(WindowsFeatureStatus status, WindowsAppPaths paths) =>
        status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            string.Equals(check.Path, paths.LogsDirectory, StringComparison.OrdinalIgnoreCase))
        ?? status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            (check.Label.Contains("日志", StringComparison.OrdinalIgnoreCase) ||
             check.Path.Contains("logs", StringComparison.OrdinalIgnoreCase)));

    private static int CountFound(params WindowsPathCheck?[] checks) =>
        checks.Count(check => check?.Exists == true);

    private static string StateTextFor(WindowsPathCheck? check) =>
        check?.StateText ?? "未检测";

    private static string ResourceKindText(WindowsPathCheck check)
    {
        var kind = check.IsDirectory ? "目录" : "文件";
        return check.Exists ? $"已找到{kind}" : check.IsRequired ? $"缺少{kind}" : $"可选{kind}";
    }

    private static string BuildPrimaryInsight(WindowsPathCheck? usageArchiveCheck, WindowsPathCheck? logsCheck)
    {
        if (usageArchiveCheck?.Exists == true && logsCheck?.Exists == true)
        {
            return "已找到本机用量归档目录和日志目录，可核对 usage-archive 中的统计来源，并通过 logs 追踪刷新、代理转发和成本计算问题。";
        }

        if (usageArchiveCheck?.Exists == true)
        {
            return "已找到本机用量归档目录；日志目录尚未出现，仍可查看已有统计记录，建议在刷新或代理运行后再次检测日志。";
        }

        if (logsCheck?.Exists == true)
        {
            return "已找到本机日志目录；用量归档目录尚未出现，可先查看刷新或代理日志，再运行一次用量统计生成归档。";
        }

        return "尚未找到本机用量归档目录和日志目录；运行统计刷新、代理转发或诊断导出后，再次检测即可确认 usage-archive 与 logs 来源。";
    }
}
