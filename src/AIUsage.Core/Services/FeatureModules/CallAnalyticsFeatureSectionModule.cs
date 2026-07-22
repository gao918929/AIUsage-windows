using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

internal sealed class CallAnalyticsFeatureSectionModule : IFeatureSectionModule
{
    public AppSectionId Section => AppSectionId.CallAnalytics;

    public WindowsFeatureContent Create(WindowsFeatureStatus status, WindowsAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(paths);

        var logsDirectoryCheck = FindDirectoryCheck(status, paths.LogsDirectory, "日志");
        var usageArchiveDirectoryCheck = FindDirectoryCheck(status, paths.UsageArchiveDirectory, "归档");
        var detectedSources = CountFound(logsDirectoryCheck, usageArchiveDirectoryCheck);
        var canCopyDiagnostics = status.Actions.Any(action => action.Kind == WindowsFeatureActionKind.CopyDiagnostics);
        var actionCountText = status.Actions.Count == 0 ? "无可用操作" : $"{status.Actions.Count} 项";

        return new WindowsFeatureContent(
            BuildPrimaryInsight(logsDirectoryCheck, usageArchiveDirectoryCheck),
            new[]
            {
                new WindowsFeatureMetric("代理日志 logs", StateText(logsDirectoryCheck), DescribeMetric(
                    logsDirectoryCheck,
                    paths.LogsDirectory,
                    "代理调用日志目录，记录请求转发、模型响应、上游错误、超时和重试信息。")),
                new WindowsFeatureMetric("用量归档 usage-archive", StateText(usageArchiveDirectoryCheck), DescribeMetric(
                    usageArchiveDirectoryCheck,
                    paths.UsageArchiveDirectory,
                    "用量归档目录，用于沉淀历史请求、模型消耗和按天归集的调用数据。")),
                new WindowsFeatureMetric("数据源命中", $"{detectedSources}/2", "代理日志目录与用量归档目录的发现数量，决定调用分析可读取的数据范围。"),
                new WindowsFeatureMetric("本机操作", actionCountText, "当前页面可执行的打开目录、复制诊断或刷新扫描操作。")
            },
            new[]
            {
                new WindowsFeatureWorkflow(
                    "读取调用日志",
                    $"打开 {logsDirectoryCheck?.Path ?? paths.LogsDirectory}，按时间窗口读取代理请求、模型、节点、状态码、耗时和错误摘要。",
                    logsDirectoryCheck?.Exists == true ? "可读取" : "需生成日志"),
                new WindowsFeatureWorkflow(
                    "定位失败率",
                    "从代理日志中汇总 4xx、5xx、超时、限流和上游鉴权失败，并按模型、供应商或代理节点分组定位异常来源。",
                    logsDirectoryCheck?.Exists == true ? "可分析" : "缺少日志"),
                new WindowsFeatureWorkflow(
                    "打开用量归档",
                    $"打开 {usageArchiveDirectoryCheck?.Path ?? paths.UsageArchiveDirectory}，核对历史调用量、归档批次和日志分析结果是否一致。",
                    usageArchiveDirectoryCheck?.Exists == true ? "可打开" : "需生成归档"),
                new WindowsFeatureWorkflow(
                    "复制诊断",
                    "复制代理日志、用量归档、路径扫描结果和页面操作状态，便于排查日志缺失、归档断档或失败率统计异常。",
                    canCopyDiagnostics ? "可执行" : "需刷新")
            },
            status.PathChecks
                .Select(check => new WindowsFeatureResource(check.Label, check.Path, ResourceKindText(check)))
                .ToArray());
    }

    private static WindowsPathCheck? FindDirectoryCheck(
        WindowsFeatureStatus status,
        string expectedPath,
        string labelFragment)
    {
        return status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            string.Equals(check.Path, expectedPath, StringComparison.OrdinalIgnoreCase))
        ?? status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            check.Label.Contains(labelFragment, StringComparison.OrdinalIgnoreCase));
    }

    private static int CountFound(params WindowsPathCheck?[] checks) =>
        checks.Count(check => check?.Exists == true);

    private static string StateText(WindowsPathCheck? check) =>
        check?.StateText ?? "未检测";

    private static string DescribeMetric(WindowsPathCheck? check, string expectedPath, string description)
    {
        if (check is null)
        {
            return $"{description} 当前扫描未返回该路径，预期位置：{expectedPath}";
        }

        return check.Exists
            ? $"{description} 当前路径：{check.Path}"
            : $"{description} 预期位置：{check.Path}";
    }

    private static string ResourceKindText(WindowsPathCheck check)
    {
        var kind = check.IsDirectory ? "目录" : "文件";
        return check.Exists ? $"已找到{kind}" : check.IsRequired ? $"缺少{kind}" : $"可选{kind}";
    }

    private static string BuildPrimaryInsight(
        WindowsPathCheck? logsDirectoryCheck,
        WindowsPathCheck? usageArchiveDirectoryCheck)
    {
        if (logsDirectoryCheck?.Exists == true && usageArchiveDirectoryCheck?.Exists == true)
        {
            return "已找到代理日志 logs 和用量归档 usage-archive，可读取调用明细、失败率、模型分布和历史归档数据，辅助分析代理节点与上游供应商表现。";
        }

        if (logsDirectoryCheck?.Exists == true)
        {
            return "已找到代理日志 logs，可先分析请求状态、模型耗时和失败来源；用量归档 usage-archive 出现后可继续核对历史调用量。";
        }

        if (usageArchiveDirectoryCheck?.Exists == true)
        {
            return "已找到用量归档 usage-archive，可查看历史调用沉淀；建议继续生成代理日志 logs，以便定位实时失败率和节点异常。";
        }

        return "尚未找到代理日志 logs 和用量归档 usage-archive；启动代理并产生调用后刷新，即可进入调用日志读取、失败率分析和归档核对流程。";
    }
}
