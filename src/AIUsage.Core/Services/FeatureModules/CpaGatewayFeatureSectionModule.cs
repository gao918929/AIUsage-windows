using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

internal sealed class CpaGatewayFeatureSectionModule : IFeatureSectionModule
{
    public AppSectionId Section => AppSectionId.CpaGateway;

    public WindowsFeatureContent Create(WindowsFeatureStatus status, WindowsAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(paths);

        var gatewayDirectoryCheck = FindGatewayDirectoryCheck(status, paths);
        var logsDirectoryCheck = FindLogsDirectoryCheck(status, paths);
        var credentialsFileCheck = FindCredentialsFileCheck(status, paths);
        var canCopyDiagnostics = status.Actions.Any(action => action.Kind == WindowsFeatureActionKind.CopyDiagnostics);
        var actionCountText = status.Actions.Count == 0 ? "无可用操作" : $"{status.Actions.Count} 项";

        return new WindowsFeatureContent(
            BuildPrimaryInsight(gatewayDirectoryCheck, logsDirectoryCheck, credentialsFileCheck),
            new[]
            {
                new WindowsFeatureMetric("运行目录", StateTextFor(gatewayDirectoryCheck), "本地 CLIProxyAPI 网关程序、配置和运行时文件所在目录"),
                new WindowsFeatureMetric("日志目录", StateTextFor(logsDirectoryCheck), "代理启动、请求转发、模型调用和失败诊断记录的保存位置"),
                new WindowsFeatureMetric("凭据文件", StateTextFor(credentialsFileCheck), "AIUsage 加密凭据索引，用于确认网关可读取供应商密钥状态"),
                new WindowsFeatureMetric("本机操作", actionCountText, "当前页面可执行的打开目录、查看文件或复制诊断操作")
            },
            new[]
            {
                new WindowsFeatureWorkflow("准备运行目录", $"确认 {gatewayDirectoryCheck?.Path ?? paths.CliProxyApiDirectory} 可用于存放 CLIProxyAPI 网关程序、配置文件和临时运行数据。", gatewayDirectoryCheck?.Exists == true ? "已准备" : "可创建"),
                new WindowsFeatureWorkflow("检查凭据", $"检查 {credentialsFileCheck?.Path ?? paths.CredentialsFile} 是否存在，确认 OpenAI、Anthropic 或其他供应商密钥已进入 AIUsage 凭据库。", credentialsFileCheck?.Exists == true ? "已找到" : "需配置"),
                new WindowsFeatureWorkflow("查看日志", $"打开 {logsDirectoryCheck?.Path ?? paths.LogsDirectory}，定位代理启动失败、上游鉴权失败、限流或模型路由异常。", logsDirectoryCheck?.Exists == true ? "可查看" : "可创建"),
                new WindowsFeatureWorkflow("复制诊断", "复制运行目录、日志目录、凭据文件状态和页面操作清单，便于排查本地 CPA 网关不可达或转发失败。", canCopyDiagnostics ? "可执行" : "需刷新")
            },
            BuildResources(status, paths));
    }

    private static WindowsPathCheck? FindGatewayDirectoryCheck(WindowsFeatureStatus status, WindowsAppPaths paths) =>
        status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            string.Equals(check.Path, paths.CliProxyApiDirectory, StringComparison.OrdinalIgnoreCase))
        ?? status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            (check.Label.Contains("CLIProxyAPI", StringComparison.OrdinalIgnoreCase) ||
             check.Label.Contains("网关", StringComparison.OrdinalIgnoreCase)));

    private static WindowsPathCheck? FindLogsDirectoryCheck(WindowsFeatureStatus status, WindowsAppPaths paths) =>
        status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            string.Equals(check.Path, paths.LogsDirectory, StringComparison.OrdinalIgnoreCase))
        ?? status.PathChecks.FirstOrDefault(check =>
            check.IsDirectory &&
            check.Label.Contains("日志", StringComparison.OrdinalIgnoreCase));

    private static WindowsPathCheck? FindCredentialsFileCheck(WindowsFeatureStatus status, WindowsAppPaths paths) =>
        status.PathChecks.FirstOrDefault(check =>
            !check.IsDirectory &&
            string.Equals(check.Path, paths.CredentialsFile, StringComparison.OrdinalIgnoreCase))
        ?? status.PathChecks.FirstOrDefault(check =>
            !check.IsDirectory &&
            check.Label.Contains("凭据", StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<WindowsFeatureResource> BuildResources(WindowsFeatureStatus status, WindowsAppPaths paths)
    {
        var resources = status.PathChecks
            .Select(check => new WindowsFeatureResource(check.Label, check.Path, check.IsDirectory ? "目录" : "文件"))
            .ToList();

        AddResourceIfMissing(resources, "CLIProxyAPI 运行目录", paths.CliProxyApiDirectory, "目录");
        AddResourceIfMissing(resources, "代理日志目录", paths.LogsDirectory, "目录");
        AddResourceIfMissing(resources, "AIUsage 凭据文件", paths.CredentialsFile, "文件");

        return resources;
    }

    private static void AddResourceIfMissing(ICollection<WindowsFeatureResource> resources, string label, string path, string kindText)
    {
        if (resources.Any(resource => string.Equals(resource.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        resources.Add(new WindowsFeatureResource(label, path, kindText));
    }

    private static string StateTextFor(WindowsPathCheck? check) =>
        check?.StateText ?? "未检测";

    private static string BuildPrimaryInsight(
        WindowsPathCheck? gatewayDirectoryCheck,
        WindowsPathCheck? logsDirectoryCheck,
        WindowsPathCheck? credentialsFileCheck)
    {
        if (gatewayDirectoryCheck?.Exists == true && logsDirectoryCheck?.Exists == true && credentialsFileCheck?.Exists == true)
        {
            return "CLIProxyAPI 运行目录、日志目录和 AIUsage 凭据文件均已就绪，可直接检查本地 CPA 网关启动、转发和诊断链路。";
        }

        if (gatewayDirectoryCheck?.Exists == true && credentialsFileCheck?.Exists == true)
        {
            return "CLIProxyAPI 运行目录和凭据文件已找到；建议继续确认日志目录，以便追踪 CPA 网关启动和请求转发问题。";
        }

        if (gatewayDirectoryCheck?.Exists == true)
        {
            return "已找到 CLIProxyAPI 运行目录；继续检查凭据文件和日志目录后，本地 CPA 网关即可进入可诊断的运行状态。";
        }

        return "尚未找到 CLIProxyAPI 运行目录；可先准备本地 CPA 网关目录，再补齐凭据文件和日志目录用于启动与排障。";
    }
}
