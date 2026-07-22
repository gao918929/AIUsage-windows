using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

internal sealed class ClaudeFeatureSectionModule : IFeatureSectionModule
{
    public AppSectionId Section => AppSectionId.Claude;

    public WindowsFeatureContent Create(WindowsFeatureStatus status, WindowsAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(paths);

        var claudeDirectoryCheck = FindClaudeDirectoryCheck(status, paths);
        var settingsCheck = FindSettingsCheck(status);
        var settingsPath = settingsCheck?.Path ?? Path.Combine(paths.ClaudeDirectory, "settings.json");
        var canCopyDiagnostics = status.Actions.Any(action => action.Kind == WindowsFeatureActionKind.CopyDiagnostics);
        var actionCountText = status.Actions.Count == 0 ? "无可用操作" : $"{status.Actions.Count} 项";

        return new WindowsFeatureContent(
            BuildPrimaryInsight(claudeDirectoryCheck, settingsCheck),
            new[]
            {
                new WindowsFeatureMetric(".claude 目录", StateTextFor(claudeDirectoryCheck), "Claude Code 与 Claude Desktop 的本机配置根目录检测结果"),
                new WindowsFeatureMetric("settings.json", StateTextFor(settingsCheck), "用于确认 Claude 设置、权限策略和代理接入状态"),
                new WindowsFeatureMetric("本机操作", actionCountText, "当前页面可执行的打开目录、打开设置或复制诊断操作"),
                new WindowsFeatureMetric("诊断信息", canCopyDiagnostics ? "可复制" : "需刷新", "整理 .claude、settings.json 与路径状态，便于排查 Claude 调用问题")
            },
            new[]
            {
                new WindowsFeatureWorkflow("检测配置", "扫描 Windows 用户目录下的 .claude 与 settings.json，确认 Claude Code / Claude Desktop 是否已写入本机配置。", status.PathChecks.Count == 0 ? "无路径" : "可执行"),
                new WindowsFeatureWorkflow("打开设置", $"打开 {settingsPath}，核对模型、权限和环境配置。", settingsCheck?.Exists == true ? "可打开" : "未找到"),
                new WindowsFeatureWorkflow("接入代理", "根据 settings.json 与 AIUsage 代理配置核对 Anthropic 兼容入口，帮助 Claude Code / Claude Desktop 走统一节点。", claudeDirectoryCheck?.Exists == true ? "可配置" : "先完成登录"),
                new WindowsFeatureWorkflow("复制诊断", "复制 .claude、settings.json、扫描状态和可执行操作，用于定位代理不可达、凭据缺失或配置未生效。", canCopyDiagnostics ? "可执行" : "需刷新")
            },
            status.PathChecks
                .Select(check => new WindowsFeatureResource(check.Label, check.Path, check.IsDirectory ? "目录" : "文件"))
                .ToArray());
    }

    private static WindowsPathCheck? FindClaudeDirectoryCheck(WindowsFeatureStatus status, WindowsAppPaths paths) =>
        status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            string.Equals(check.Path, paths.ClaudeDirectory, StringComparison.OrdinalIgnoreCase))
        ?? status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            check.Label.Contains("Claude", StringComparison.OrdinalIgnoreCase));

    private static WindowsPathCheck? FindSettingsCheck(WindowsFeatureStatus status) =>
        status.PathChecks.FirstOrDefault(check =>
            !check.IsDirectory &&
            check.Label.Contains("settings.json", StringComparison.OrdinalIgnoreCase))
        ?? status.PathChecks.FirstOrDefault(check =>
            !check.IsDirectory &&
            check.Path.EndsWith("settings.json", StringComparison.OrdinalIgnoreCase));

    private static string StateTextFor(WindowsPathCheck? check) =>
        check?.StateText ?? "未检测";

    private static string BuildPrimaryInsight(WindowsPathCheck? claudeDirectoryCheck, WindowsPathCheck? settingsCheck)
    {
        if (claudeDirectoryCheck?.Exists == true && settingsCheck?.Exists == true)
        {
            return "已找到 .claude 和 settings.json，可直接管理 Claude Code / Claude Desktop 的本机配置、代理接入与诊断信息。";
        }

        if (claudeDirectoryCheck?.Exists == true)
        {
            return "已找到 .claude，settings.json 尚未出现；可先打开配置目录确认登录状态，或在 Claude 写入设置后刷新检测。";
        }

        return "尚未找到 .claude；安装并登录 Claude Code 或 Claude Desktop 后刷新，即可接管配置检测、设置打开和代理诊断。";
    }
}
