using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

internal sealed class SubscriptionsFeatureSectionModule : IFeatureSectionModule
{
    public AppSectionId Section => AppSectionId.Subscriptions;

    public WindowsFeatureContent Create(WindowsFeatureStatus status, WindowsAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(paths);

        var credentialsCheck = FindByPath(status, paths.CredentialsFile);
        var profilesCheck = FindByPath(status, paths.ProfilesDirectory);
        var claudeCheck = FindByPath(status, paths.ClaudeDirectory);
        var codexCheck = FindByPath(status, paths.CodexDirectory);
        var detectedPaths = status.PathChecks.Count(check => check.Exists);
        var toolConfigCount = CountFound(claudeCheck, codexCheck);

        var resources = status.PathChecks
            .Select(check => new WindowsFeatureResource(check.Label, check.Path, ResourceKindText(check)))
            .ToList();

        AddResource(resources, "AIUsage 设置目录", paths.SettingsDirectory, "目录");
        AddResource(resources, "运行日志目录", paths.LogsDirectory, "目录");
        AddResource(resources, "用量归档目录", paths.UsageArchiveDirectory, "目录");

        return new WindowsFeatureContent(
            "订阅账号页用于汇总 Windows 本机的订阅凭据与账号资料：凭据文件保存账号授权信息，账号资料目录保存可切换的本地资料，并同步检测 Claude 与 Codex 配置目录，便于判断已登录工具能否被 AIUsage 识别。",
            new[]
            {
                new WindowsFeatureMetric("凭据文件", StateText(credentialsCheck), "检查 AIUsage 订阅账号凭据文件是否已落盘。"),
                new WindowsFeatureMetric("账号资料", StateText(profilesCheck), "检查本机账号资料目录是否可用于保存多账号配置。"),
                new WindowsFeatureMetric("工具配置", $"{toolConfigCount}/2", "Claude 与 Codex 配置目录的发现数量。"),
                new WindowsFeatureMetric("路径覆盖", $"{detectedPaths}/{status.PathChecks.Count}", "当前订阅账号页已找到的文件和目录。")
            },
            new[]
            {
                new WindowsFeatureWorkflow(
                    "核对凭据文件",
                    "确认 credentials.json 是否存在；该文件用于集中保存订阅账号授权信息，迁移或排障前应优先确认它的位置。",
                    StateText(credentialsCheck)),
                new WindowsFeatureWorkflow(
                    "整理账号资料目录",
                    "确认 profiles 目录是否可用；多账号资料、导入记录和本机切换信息会围绕该目录组织。",
                    StateText(profilesCheck)),
                new WindowsFeatureWorkflow(
                    "检测 Claude 与 Codex",
                    "同时查看 .claude 与 .codex 配置目录，判断当前 Windows 用户下 Claude Code、Claude Desktop 或 Codex CLI 的登录资料是否可被识别。",
                    toolConfigCount == 2 ? "均已找到" : $"{toolConfigCount}/2 已找到"),
                new WindowsFeatureWorkflow(
                    "复制诊断信息",
                    "将凭据文件、账号资料目录和工具配置检测结果汇总，便于排查订阅账号读取或迁移问题。",
                    status.Actions.Count == 0 ? "无操作" : "可执行")
            },
            resources);
    }

    private static WindowsPathCheck? FindByPath(WindowsFeatureStatus status, string path) =>
        status.PathChecks.FirstOrDefault(check => string.Equals(check.Path, path, StringComparison.OrdinalIgnoreCase));

    private static int CountFound(params WindowsPathCheck?[] checks) =>
        checks.Count(check => check?.Exists == true);

    private static string StateText(WindowsPathCheck? check) =>
        check is null ? "未检测" : check.StateText;

    private static string ResourceKindText(WindowsPathCheck check)
    {
        var kind = check.IsDirectory ? "目录" : "文件";
        return check.Exists ? $"已找到{kind}" : check.IsRequired ? $"缺少{kind}" : $"可选{kind}";
    }

    private static void AddResource(ICollection<WindowsFeatureResource> resources, string label, string path, string kindText)
    {
        if (resources.Any(resource => string.Equals(resource.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        resources.Add(new WindowsFeatureResource(label, path, kindText));
    }
}
