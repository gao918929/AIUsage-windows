using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

public sealed class WindowsFeatureScanner
{
    private readonly WindowsAppPaths paths;
    private readonly Func<string, bool> directoryExists;
    private readonly Func<string, bool> fileExists;

    public WindowsFeatureScanner(
        WindowsAppPaths paths,
        Func<string, bool>? directoryExists = null,
        Func<string, bool>? fileExists = null)
    {
        this.paths = paths ?? throw new ArgumentNullException(nameof(paths));
        this.directoryExists = directoryExists ?? Directory.Exists;
        this.fileExists = fileExists ?? File.Exists;
    }

    public IReadOnlyList<WindowsFeatureStatus> ScanAll() =>
        AppSection.DefaultNavigation.Select(section => Scan(section.Id)).ToArray();

    public WindowsFeatureStatus Scan(AppSectionId section)
    {
        var checks = CreatePathChecks(section);
        var isReady = checks.Count == 0 || checks.Any(check => check.Exists) || section is AppSectionId.Dashboard or AppSectionId.Settings;

        return new WindowsFeatureStatus(
            section,
            TitleFor(section),
            DescriptionFor(section),
            SummaryFor(section, checks),
            isReady,
            checks,
            CreateActions(section, checks));
    }

    public static string TitleFor(AppSectionId section) =>
        section switch
        {
            AppSectionId.Dashboard => "总览",
            AppSectionId.Subscriptions => "订阅账号",
            AppSectionId.CpaGateway => "CPA 网关",
            AppSectionId.ApiProviders => "API 提供商",
            AppSectionId.Claude => "Claude 管理",
            AppSectionId.Codex => "Codex 管理",
            AppSectionId.OpenCode => "OpenCode 管理",
            AppSectionId.UsageStats => "用量统计",
            AppSectionId.CallAnalytics => "调用分析",
            AppSectionId.Inbox => "收件箱",
            AppSectionId.Settings => "设置",
            _ => section.ToString()
        };

    private static string DescriptionFor(AppSectionId section) =>
        section switch
        {
            AppSectionId.Dashboard => "汇总本机 AI 工具配置、用量归档和需要处理的风险。",
            AppSectionId.Subscriptions => "管理订阅类账号、凭据归档和批量导入入口。",
            AppSectionId.CpaGateway => "准备本地 OpenAI 兼容代理网关运行目录和配置。",
            AppSectionId.ApiProviders => "维护 OpenAI、Anthropic、Gemini 等 API 供应商链接配置。",
            AppSectionId.Claude => "检测 Claude Code/Claude Desktop 的本地配置目录。",
            AppSectionId.Codex => "检测 Codex CLI 配置、认证和非代理用量归档。",
            AppSectionId.OpenCode => "检测 OpenCode 会话账本、配置目录和代理状态。",
            AppSectionId.UsageStats => "查看本地用量归档、日志目录和成本统计来源。",
            AppSectionId.CallAnalytics => "读取代理调用日志，为模型、节点和失败率分析做准备。",
            AppSectionId.Inbox => "集中显示导入、配置迁移和运行时提醒。",
            AppSectionId.Settings => "保存 Windows 版主题、语言、刷新频率和代理安全选项。",
            _ => "Windows 功能区"
        };

    private static string SummaryFor(AppSectionId section, IReadOnlyList<WindowsPathCheck> checks)
    {
        if (section == AppSectionId.Dashboard)
        {
            var foundCount = checks.Count(check => check.Exists);
            return $"已检测 {checks.Count} 个本机路径，{foundCount} 个可用。";
        }

        if (checks.Count == 0)
        {
            return "该功能区已接入 Windows 导航。";
        }

        return checks.Any(check => check.Exists)
            ? "已找到可用的本机配置或数据路径。"
            : "尚未找到本机配置，安装或登录对应工具后点击刷新。";
    }

    private IReadOnlyList<WindowsPathCheck> CreatePathChecks(AppSectionId section)
    {
        return section switch
        {
            AppSectionId.Dashboard => new[]
            {
                DirectoryCheck("AIUsage 设置目录", paths.SettingsDirectory, isRequired: false),
                DirectoryCheck("用量归档目录", paths.UsageArchiveDirectory, isRequired: false),
                DirectoryCheck("Codex 配置目录", paths.CodexDirectory, isRequired: false),
                DirectoryCheck("Claude 配置目录", paths.ClaudeDirectory, isRequired: false),
                DirectoryCheck("OpenCode 配置目录", paths.OpenCodeConfigDirectory, isRequired: false)
            },
            AppSectionId.Subscriptions => new[]
            {
                FileCheck("凭据文件", paths.CredentialsFile, isRequired: false),
                DirectoryCheck("账号资料目录", paths.ProfilesDirectory, isRequired: false),
                DirectoryCheck("Claude 配置目录", paths.ClaudeDirectory, isRequired: false),
                DirectoryCheck("Codex 配置目录", paths.CodexDirectory, isRequired: false)
            },
            AppSectionId.CpaGateway => new[]
            {
                DirectoryCheck("CLIProxyAPI 目录", paths.CliProxyApiDirectory, isRequired: false),
                DirectoryCheck("日志目录", paths.LogsDirectory, isRequired: false),
                FileCheck("凭据文件", paths.CredentialsFile, isRequired: false)
            },
            AppSectionId.ApiProviders => new[]
            {
                FileCheck("设置文件", paths.SettingsFile, isRequired: false),
                FileCheck("凭据文件", paths.CredentialsFile, isRequired: false)
            },
            AppSectionId.Claude => new[]
            {
                DirectoryCheck("Claude 配置目录", paths.ClaudeDirectory, isRequired: true),
                FileCheck("Claude settings.json", Path.Combine(paths.ClaudeDirectory, "settings.json"), isRequired: false)
            },
            AppSectionId.Codex => new[]
            {
                DirectoryCheck("Codex 配置目录", paths.CodexDirectory, isRequired: true),
                FileCheck("Codex config.toml", Path.Combine(paths.CodexDirectory, "config.toml"), isRequired: false),
                FileCheck("Codex auth.json", Path.Combine(paths.CodexDirectory, "auth.json"), isRequired: false)
            },
            AppSectionId.OpenCode => new[]
            {
                DirectoryCheck("OpenCode AppData 目录", paths.OpenCodeAppDataDirectory, isRequired: false),
                DirectoryCheck("OpenCode 配置目录", paths.OpenCodeConfigDirectory, isRequired: true)
            },
            AppSectionId.UsageStats => new[]
            {
                DirectoryCheck("用量归档目录", paths.UsageArchiveDirectory, isRequired: false),
                DirectoryCheck("日志目录", paths.LogsDirectory, isRequired: false)
            },
            AppSectionId.CallAnalytics => new[]
            {
                DirectoryCheck("代理日志目录", paths.LogsDirectory, isRequired: false),
                DirectoryCheck("用量归档目录", paths.UsageArchiveDirectory, isRequired: false)
            },
            AppSectionId.Inbox => new[]
            {
                DirectoryCheck("AIUsage 设置目录", paths.SettingsDirectory, isRequired: false),
                DirectoryCheck("账号资料目录", paths.ProfilesDirectory, isRequired: false),
                DirectoryCheck("日志目录", paths.LogsDirectory, isRequired: false)
            },
            AppSectionId.Settings => new[]
            {
                DirectoryCheck("设置目录", paths.SettingsDirectory, isRequired: false),
                FileCheck("设置文件", paths.SettingsFile, isRequired: false),
                DirectoryCheck("日志目录", paths.LogsDirectory, isRequired: false)
            },
            _ => Array.Empty<WindowsPathCheck>()
        };
    }

    private IReadOnlyList<WindowsFeatureAction> CreateActions(AppSectionId section, IReadOnlyList<WindowsPathCheck> checks)
    {
        var actions = new List<WindowsFeatureAction>
        {
            new("刷新状态", "重新扫描本机配置和数据路径。", WindowsFeatureActionKind.Refresh)
        };

        var firstDirectory = checks.FirstOrDefault(check => check.IsDirectory && (check.Exists || !check.IsRequired));
        if (firstDirectory is not null)
        {
            actions.Add(new(
                "打开目录",
                firstDirectory.Path,
                WindowsFeatureActionKind.OpenDirectory,
                firstDirectory.Path,
                IsDirectory: true,
                CanCreate: !firstDirectory.IsRequired));
        }

        var firstFile = checks.FirstOrDefault(check => !check.IsDirectory);
        if (firstFile is not null)
        {
            actions.Add(new(
                "打开配置文件",
                firstFile.Path,
                WindowsFeatureActionKind.OpenFile,
                firstFile.Path,
                IsDirectory: false,
                CanCreate: section is AppSectionId.Settings or AppSectionId.ApiProviders));
        }

        if (section == AppSectionId.Settings)
        {
            actions.Add(new("保存偏好设置", "写入 AIUsage Windows 设置文件。", WindowsFeatureActionKind.SaveSettings, paths.SettingsFile));
        }

        actions.Add(new("复制诊断", "复制当前功能区路径和状态。", WindowsFeatureActionKind.CopyDiagnostics));
        return actions;
    }

    private WindowsPathCheck DirectoryCheck(string label, string path, bool isRequired) =>
        new(label, path, directoryExists(path), IsDirectory: true, isRequired);

    private WindowsPathCheck FileCheck(string label, string path, bool isRequired) =>
        new(label, path, fileExists(path), IsDirectory: false, isRequired);
}
