using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

internal sealed class CodexFeatureSectionModule : IFeatureSectionModule
{
    public AppSectionId Section => AppSectionId.Codex;

    public WindowsFeatureContent Create(WindowsFeatureStatus status, WindowsAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(paths);

        var codexDirectory = FindPathCheck(status, ".codex", paths.CodexDirectory)
            ?? FindPathCheck(status, "Codex 配置目录", paths.CodexDirectory);
        var configToml = FindPathCheck(status, "config.toml");
        var authJson = FindPathCheck(status, "auth.json");
        var foundCount = status.PathChecks.Count(check => check.Exists);
        var totalCount = status.PathChecks.Count;

        return new WindowsFeatureContent(
            CreatePrimaryInsight(codexDirectory, configToml, authJson),
            new[]
            {
                new WindowsFeatureMetric(".codex", PresenceText(codexDirectory), DescribeMetric(
                    codexDirectory,
                    "Codex CLI 主目录，保存本机配置、认证和会话相关文件。")),
                new WindowsFeatureMetric("config.toml", PresenceText(configToml), DescribeMetric(
                    configToml,
                    "检测 Codex CLI 的模型、沙箱、审批和代理相关设置。")),
                new WindowsFeatureMetric("auth.json", AuthStateText(authJson), DescribeMetric(
                    authJson,
                    "检测本机登录凭据文件，用来判断 Codex CLI 是否已经完成授权。")),
                new WindowsFeatureMetric("路径命中", $"{foundCount}/{totalCount}", "当前 Codex 功能区已识别的本机资源数量。")
            },
            new[]
            {
                new WindowsFeatureWorkflow("检查配置", CreateConfigWorkflowDetail(codexDirectory, configToml), WorkflowState(configToml, "可检查", "需配置")),
                new WindowsFeatureWorkflow("检查登录", CreateAuthWorkflowDetail(codexDirectory, authJson), authJson?.Exists == true ? "已登录" : "需登录"),
                new WindowsFeatureWorkflow("查看非代理用量来源", CreateUsageSourceWorkflowDetail(codexDirectory, authJson), status.IsReady ? "可诊断" : "需先检测"),
                new WindowsFeatureWorkflow("复制诊断", "复制 Codex 路径检测结果，排查配置目录、登录文件和本机用量来源是否一致。", totalCount == 0 ? "无路径" : "可执行")
            },
            status.PathChecks
                .Select(check => new WindowsFeatureResource(
                    check.Label,
                    check.Path,
                    check.IsDirectory ? $"目录，{PresenceText(check)}" : $"文件，{PresenceText(check)}"))
                .ToArray());
    }

    private static WindowsPathCheck? FindPathCheck(
        WindowsFeatureStatus status,
        string labelOrPathFragment,
        string? exactPath = null)
    {
        return status.PathChecks.FirstOrDefault(check =>
            (exactPath is not null && string.Equals(check.Path, exactPath, StringComparison.OrdinalIgnoreCase))
            || check.Label.Contains(labelOrPathFragment, StringComparison.OrdinalIgnoreCase)
            || check.Path.EndsWith(labelOrPathFragment, StringComparison.OrdinalIgnoreCase));
    }

    private static string CreatePrimaryInsight(
        WindowsPathCheck? codexDirectory,
        WindowsPathCheck? configToml,
        WindowsPathCheck? authJson)
    {
        if (codexDirectory?.Exists == true && configToml?.Exists == true && authJson?.Exists == true)
        {
            return "已找到 Codex CLI 的 .codex 目录、config.toml 和 auth.json，可核对本机配置、登录状态和直接 CLI 用量来源。";
        }

        if (codexDirectory?.Exists == true)
        {
            return "已找到 Codex CLI 的 .codex 目录，可继续检查 config.toml 配置和 auth.json 登录文件，确认当前是否为直连 CLI 用量。";
        }

        return "尚未找到 Codex CLI 的 .codex 目录；安装或登录 Codex CLI 后刷新，即可继续检测 config.toml 和 auth.json。";
    }

    private static string CreateConfigWorkflowDetail(WindowsPathCheck? codexDirectory, WindowsPathCheck? configToml)
    {
        if (configToml?.Exists == true)
        {
            return $"打开 {configToml.Path}，核对模型、沙箱、审批模式和代理相关配置。";
        }

        if (codexDirectory?.Exists == true)
        {
            return $"已找到 {codexDirectory.Path}，但尚未发现 config.toml，可在该目录中创建或由 Codex CLI 写入配置。";
        }

        return "先安装或运行 Codex CLI，让本机生成 .codex 目录，再检查 config.toml。";
    }

    private static string CreateAuthWorkflowDetail(WindowsPathCheck? codexDirectory, WindowsPathCheck? authJson)
    {
        if (authJson?.Exists == true)
        {
            return $"已检测到 {authJson.Path}，可作为本机 Codex CLI 已登录的依据之一。";
        }

        if (codexDirectory?.Exists == true)
        {
            return $"已找到 {codexDirectory.Path}，但尚未发现 auth.json，请在终端完成 Codex CLI 登录后刷新。";
        }

        return "尚未发现 .codex 目录和 auth.json，请先完成 Codex CLI 安装与登录。";
    }

    private static string CreateUsageSourceWorkflowDetail(WindowsPathCheck? codexDirectory, WindowsPathCheck? authJson)
    {
        if (codexDirectory?.Exists == true && authJson?.Exists == true)
        {
            return "当前检测到本机 Codex CLI 登录文件；直连产生的用量通常不会进入 CPA 网关代理日志，可结合用量统计页和诊断信息核对来源。";
        }

        return "非代理用量需要先确认 .codex 目录和 auth.json；缺少登录文件时，诊断结果会提示当前无法确认直连 CLI 来源。";
    }

    private static string DescribeMetric(WindowsPathCheck? check, string description)
    {
        if (check is null)
        {
            return $"{description} 当前扫描未返回该路径。";
        }

        return check.Exists
            ? $"{description} 当前路径：{check.Path}"
            : $"{description} 预期路径：{check.Path}";
    }

    private static string PresenceText(WindowsPathCheck? check) =>
        check is null
            ? "未检测"
            : check.Exists ? "已找到" : "未找到";

    private static string AuthStateText(WindowsPathCheck? authJson) =>
        authJson?.Exists == true ? "已登录" : "未发现登录";

    private static string WorkflowState(WindowsPathCheck? check, string foundText, string missingText) =>
        check?.Exists == true ? foundText : missingText;
}
