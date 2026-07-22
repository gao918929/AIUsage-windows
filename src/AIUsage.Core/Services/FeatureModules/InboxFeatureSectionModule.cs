using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

internal sealed class InboxFeatureSectionModule : IFeatureSectionModule
{
    public AppSectionId Section => AppSectionId.Inbox;

    public WindowsFeatureContent Create(WindowsFeatureStatus status, WindowsAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(paths);

        var settingsDirectoryCheck = FindDirectoryCheck(status, paths.SettingsDirectory, "设置");
        var profilesDirectoryCheck = FindDirectoryCheck(status, paths.ProfilesDirectory, "资料");
        var logsDirectoryCheck = FindDirectoryCheck(status, paths.LogsDirectory, "日志");
        var detectedPaths = status.PathChecks.Count(check => check.Exists);
        var missingReminderSources = CountMissing(settingsDirectoryCheck, profilesDirectoryCheck, logsDirectoryCheck);
        var canCopyDiagnostics = status.Actions.Any(action => action.Kind == WindowsFeatureActionKind.CopyDiagnostics);

        return new WindowsFeatureContent(
            CreatePrimaryInsight(settingsDirectoryCheck, profilesDirectoryCheck, logsDirectoryCheck),
            new[]
            {
                new WindowsFeatureMetric("设置目录", StateTextFor(settingsDirectoryCheck), DescribeDirectoryMetric(settingsDirectoryCheck, paths.SettingsDirectory, "保存全局偏好、导入标记和配置迁移状态。")),
                new WindowsFeatureMetric("账号资料目录", StateTextFor(profilesDirectoryCheck), DescribeDirectoryMetric(profilesDirectoryCheck, paths.ProfilesDirectory, "保存订阅账号资料、导入批次和资料切换记录。")),
                new WindowsFeatureMetric("日志目录", StateTextFor(logsDirectoryCheck), DescribeDirectoryMetric(logsDirectoryCheck, paths.LogsDirectory, "保存运行时提醒、导入失败和迁移诊断日志。")),
                new WindowsFeatureMetric("提醒来源", $"{detectedPaths}/{status.PathChecks.Count}", "已找到的设置、资料和日志来源数量，用于生成收件箱提醒。")
            },
            new[]
            {
                new WindowsFeatureWorkflow("查看待处理提醒", CreateInboxWorkflowDetail(settingsDirectoryCheck, profilesDirectoryCheck, logsDirectoryCheck), missingReminderSources == 0 ? "可查看" : $"{missingReminderSources} 项需确认"),
                new WindowsFeatureWorkflow("打开资料目录", $"打开 {profilesDirectoryCheck?.Path ?? paths.ProfilesDirectory}，核对账号资料、导入批次和本机资料切换记录。", profilesDirectoryCheck?.Exists == true ? "可打开" : "可创建"),
                new WindowsFeatureWorkflow("核对配置迁移", $"检查 {settingsDirectoryCheck?.Path ?? paths.SettingsDirectory}，确认旧版设置、导入标记和迁移状态是否已经写入 AIUsage Windows。", settingsDirectoryCheck?.Exists == true ? "可核对" : "需初始化"),
                new WindowsFeatureWorkflow("查看运行日志", $"打开 {logsDirectoryCheck?.Path ?? paths.LogsDirectory}，定位运行时提醒、导入失败、迁移失败或后台刷新异常。", logsDirectoryCheck?.Exists == true ? "可查看" : "可创建"),
                new WindowsFeatureWorkflow("复制诊断", "复制设置目录、账号资料目录、日志目录和页面操作状态，便于排查提醒未出现、配置迁移中断或运行时异常。", canCopyDiagnostics ? "可执行" : "需刷新")
            },
            status.PathChecks
                .Select(check => new WindowsFeatureResource(check.Label, check.Path, ResourceKindText(check)))
                .ToArray());
    }

    private static WindowsPathCheck? FindDirectoryCheck(WindowsFeatureStatus status, string expectedPath, string labelFragment) =>
        status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            string.Equals(check.Path, expectedPath, StringComparison.OrdinalIgnoreCase))
        ?? status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            check.Label.Contains(labelFragment, StringComparison.OrdinalIgnoreCase));

    private static int CountMissing(params WindowsPathCheck?[] checks) =>
        checks.Count(check => check?.Exists != true);

    private static string CreatePrimaryInsight(
        WindowsPathCheck? settingsDirectoryCheck,
        WindowsPathCheck? profilesDirectoryCheck,
        WindowsPathCheck? logsDirectoryCheck)
    {
        if (settingsDirectoryCheck?.Exists == true && profilesDirectoryCheck?.Exists == true && logsDirectoryCheck?.Exists == true)
        {
            return "收件箱已找到设置目录、账号资料目录和日志目录，可集中查看导入提醒、配置迁移提醒和运行时提醒。";
        }

        if (settingsDirectoryCheck?.Exists == true && profilesDirectoryCheck?.Exists == true)
        {
            return "收件箱已找到设置目录和账号资料目录；建议继续确认日志目录，以便补齐运行时提醒和故障诊断来源。";
        }

        if (settingsDirectoryCheck?.Exists == true || profilesDirectoryCheck?.Exists == true || logsDirectoryCheck?.Exists == true)
        {
            return "收件箱已找到部分提醒来源；补齐设置、账号资料和日志目录后，可更完整地追踪导入、迁移和运行时事件。";
        }

        return "收件箱尚未找到提醒来源；初始化 AIUsage Windows 或完成账号导入后，刷新即可检测设置目录、账号资料目录和日志目录。";
    }

    private static string CreateInboxWorkflowDetail(
        WindowsPathCheck? settingsDirectoryCheck,
        WindowsPathCheck? profilesDirectoryCheck,
        WindowsPathCheck? logsDirectoryCheck)
    {
        if (settingsDirectoryCheck?.Exists == true && profilesDirectoryCheck?.Exists == true && logsDirectoryCheck?.Exists == true)
        {
            return "汇总设置目录中的迁移状态、账号资料目录中的导入批次，以及日志目录中的运行时事件，按待处理程度查看提醒。";
        }

        return "先确认设置目录、账号资料目录和日志目录的检测结果，再查看导入提醒、配置迁移提醒和运行时提醒是否完整。";
    }

    private static string DescribeDirectoryMetric(WindowsPathCheck? check, string fallbackPath, string description)
    {
        var path = check?.Path ?? fallbackPath;
        return $"{description} 当前路径：{path}";
    }

    private static string StateTextFor(WindowsPathCheck? check) =>
        check?.StateText ?? "未检测";

    private static string ResourceKindText(WindowsPathCheck check)
    {
        var kind = check.IsDirectory ? "目录" : "文件";
        return check.Exists ? $"已找到{kind}" : check.IsRequired ? $"缺少{kind}" : $"可选{kind}";
    }
}
