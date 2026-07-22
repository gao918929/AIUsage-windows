using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

internal sealed class OpenCodeFeatureSectionModule : IFeatureSectionModule
{
    public AppSectionId Section => AppSectionId.OpenCode;

    public WindowsFeatureContent Create(WindowsFeatureStatus status, WindowsAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(paths);

        var appDataDirectoryCheck = FindOpenCodeAppDataDirectoryCheck(status, paths);
        var configDirectoryCheck = FindOpenCodeConfigDirectoryCheck(status, paths);
        var canOpenDirectory = status.Actions.Any(action => action.Kind == WindowsFeatureActionKind.OpenDirectory);
        var canCopyDiagnostics = status.Actions.Any(action => action.Kind == WindowsFeatureActionKind.CopyDiagnostics);
        var actionCountText = status.Actions.Count == 0 ? "无可用操作" : $"{status.Actions.Count} 项";

        return new WindowsFeatureContent(
            BuildPrimaryInsight(appDataDirectoryCheck, configDirectoryCheck),
            new[]
            {
                new WindowsFeatureMetric("AppData 目录", StateTextFor(appDataDirectoryCheck), "OpenCode 在 Windows Roaming AppData 下保存会话账本和本机运行数据的目录检测结果"),
                new WindowsFeatureMetric(".config/opencode", StateTextFor(configDirectoryCheck), "OpenCode 节点、模型和代理相关配置目录的检测结果"),
                new WindowsFeatureMetric("本机操作", actionCountText, "当前页面可执行的刷新、打开目录和复制诊断操作"),
                new WindowsFeatureMetric("诊断信息", canCopyDiagnostics ? "可复制" : "需刷新", "汇总 AppData、.config/opencode 与路径状态，便于排查代理或账本异常")
            },
            new[]
            {
                new WindowsFeatureWorkflow("检查节点配置", $"扫描 {configDirectoryCheck?.Path ?? paths.OpenCodeConfigDirectory}，确认 OpenCode 的模型节点、代理入口和配置目录是否已写入本机。", configDirectoryCheck?.Exists == true ? "可检查" : "未找到"),
                new WindowsFeatureWorkflow("打开数据目录", $"打开 {appDataDirectoryCheck?.Path ?? paths.OpenCodeAppDataDirectory}，查看 OpenCode 会话账本、缓存和运行数据。", canOpenDirectory ? "可打开" : "未找到"),
                new WindowsFeatureWorkflow("诊断代理与账本", "复制 OpenCode AppData、.config/opencode、扫描状态和可执行操作，用于定位代理未生效、账本缺失或成本统计来源异常。", canCopyDiagnostics ? "可执行" : "需刷新"),
                new WindowsFeatureWorkflow("刷新检测", "重新扫描 Windows 用户目录、Roaming AppData 和 OpenCode 配置目录，确认安装、登录或配置迁移后的最新状态。", status.PathChecks.Count == 0 ? "无路径" : "可执行")
            },
            status.PathChecks
                .Select(check => new WindowsFeatureResource(check.Label, check.Path, check.IsDirectory ? "目录" : "文件"))
                .ToArray());
    }

    private static WindowsPathCheck? FindOpenCodeAppDataDirectoryCheck(WindowsFeatureStatus status, WindowsAppPaths paths) =>
        status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            string.Equals(check.Path, paths.OpenCodeAppDataDirectory, StringComparison.OrdinalIgnoreCase))
        ?? status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            check.Label.Contains("AppData", StringComparison.OrdinalIgnoreCase));

    private static WindowsPathCheck? FindOpenCodeConfigDirectoryCheck(WindowsFeatureStatus status, WindowsAppPaths paths) =>
        status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            string.Equals(check.Path, paths.OpenCodeConfigDirectory, StringComparison.OrdinalIgnoreCase))
        ?? status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            check.Label.Contains("配置", StringComparison.OrdinalIgnoreCase));

    private static string StateTextFor(WindowsPathCheck? check) =>
        check?.StateText ?? "未检测";

    private static string BuildPrimaryInsight(WindowsPathCheck? appDataDirectoryCheck, WindowsPathCheck? configDirectoryCheck)
    {
        if (appDataDirectoryCheck?.Exists == true && configDirectoryCheck?.Exists == true)
        {
            return "已找到 OpenCode AppData 目录和 .config/opencode，可直接管理会话账本、节点配置和代理诊断信息。";
        }

        if (configDirectoryCheck?.Exists == true)
        {
            return "已找到 .config/opencode，OpenCode 节点配置可检查；AppData 目录尚未出现，运行 OpenCode 后刷新即可追踪会话账本。";
        }

        if (appDataDirectoryCheck?.Exists == true)
        {
            return "已找到 OpenCode AppData 目录，可查看会话账本和运行数据；.config/opencode 尚未出现，完成节点配置后刷新检测。";
        }

        return "尚未找到 OpenCode AppData 目录或 .config/opencode；安装并运行 OpenCode、完成节点配置后刷新，即可接管账本检测和代理诊断。";
    }
}
