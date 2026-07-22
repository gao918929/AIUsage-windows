using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

internal sealed class ApiProvidersFeatureSectionModule : IFeatureSectionModule
{
    public AppSectionId Section => AppSectionId.ApiProviders;

    public WindowsFeatureContent Create(WindowsFeatureStatus status, WindowsAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(paths);

        var settingsCheck = FindByPath(status, paths.SettingsFile);
        var credentialsCheck = FindByPath(status, paths.CredentialsFile);
        var detectedPaths = status.PathChecks.Count(check => check.Exists);
        var configuredKeyFiles = CountFound(settingsCheck, credentialsCheck);
        var canCopyDiagnostics = status.Actions.Any(action => action.Kind == WindowsFeatureActionKind.CopyDiagnostics);
        var canOpenSettings = status.Actions.Any(action =>
            action.Kind == WindowsFeatureActionKind.OpenFile &&
            string.Equals(action.TargetPath, paths.SettingsFile, StringComparison.OrdinalIgnoreCase));

        var resources = status.PathChecks
            .Select(check => new WindowsFeatureResource(check.Label, check.Path, ResourceKindText(check)))
            .ToList();

        AddResource(resources, "API 提供商设置文件", paths.SettingsFile, "关键文件");
        AddResource(resources, "API 提供商凭据文件", paths.CredentialsFile, "关键文件");

        return new WindowsFeatureContent(
            BuildPrimaryInsight(settingsCheck, credentialsCheck),
            new[]
            {
                new WindowsFeatureMetric("settings.json", StateText(settingsCheck), "保存 OpenAI、Anthropic、Gemini 等供应商的默认模型、接口地址、代理和启用状态。"),
                new WindowsFeatureMetric("credentials.json", StateText(credentialsCheck), "保存各 API 提供商的访问凭据引用与本机凭据状态。"),
                new WindowsFeatureMetric("关键配置", $"{configuredKeyFiles}/2", "settings.json 与 credentials.json 的发现数量。"),
                new WindowsFeatureMetric("路径覆盖", $"{detectedPaths}/{status.PathChecks.Count}", "当前 API 提供商页已识别的设置与凭据路径。")
            },
            new[]
            {
                new WindowsFeatureWorkflow(
                    "编辑供应商配置",
                    $"打开 {settingsCheck?.Path ?? paths.SettingsFile}，维护 OpenAI、Anthropic、Gemini 等供应商的接口地址、默认模型、超时和代理策略。",
                    canOpenSettings ? "可打开" : settingsCheck?.Exists == true ? "可编辑" : "可创建"),
                new WindowsFeatureWorkflow(
                    "保存默认设置",
                    "将常用供应商、默认模型、备用节点和请求参数写入 settings.json，让新会话按统一偏好发起调用。",
                    settingsCheck?.Exists == true ? "可更新" : "待创建"),
                new WindowsFeatureWorkflow(
                    "核对凭据与代理",
                    "检查 credentials.json 是否可用，并核对代理地址、环境变量和供应商密钥是否匹配，减少 401、403 或代理不可达问题。",
                    credentialsCheck?.Exists == true ? "可核对" : "缺少凭据"),
                new WindowsFeatureWorkflow(
                    "复制诊断信息",
                    "汇总 settings.json、credentials.json、路径扫描结果和本机操作状态，便于排查供应商连接失败或默认模型未生效。",
                    canCopyDiagnostics ? "可执行" : "需刷新")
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

    private static string BuildPrimaryInsight(WindowsPathCheck? settingsCheck, WindowsPathCheck? credentialsCheck)
    {
        if (settingsCheck?.Exists == true && credentialsCheck?.Exists == true)
        {
            return "API 提供商页已找到 settings.json 与 credentials.json，可集中管理 OpenAI、Anthropic、Gemini 等供应商的默认模型、接口地址、凭据引用和代理策略。";
        }

        if (settingsCheck?.Exists == true)
        {
            return "API 提供商页已找到 settings.json，尚未找到 credentials.json；可以先维护供应商默认设置，再补齐访问密钥或凭据引用。";
        }

        if (credentialsCheck?.Exists == true)
        {
            return "API 提供商页已找到 credentials.json，尚未找到 settings.json；可以先核对密钥与代理，再创建默认供应商配置。";
        }

        return "API 提供商页尚未找到 settings.json 与 credentials.json；创建这两个文件后即可统一管理 OpenAI、Anthropic、Gemini 等供应商的配置、凭据和代理接入。";
    }
}
