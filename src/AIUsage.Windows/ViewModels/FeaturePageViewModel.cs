using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using AIUsage.Core.Models;
using AIUsage.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Windows.ApplicationModel.DataTransfer;

namespace AIUsage.Windows.ViewModels;

public sealed partial class FeaturePageViewModel : ObservableObject
{
    private readonly WindowsAppPaths paths;
    private readonly WindowsFeatureScanner scanner;

    [ObservableProperty]
    public partial AppSectionId Section { get; set; } = AppSectionId.Subscriptions;

    [ObservableProperty]
    public partial string Title { get; set; } = "功能详情";

    [ObservableProperty]
    public partial string Description { get; set; } = "检测本机配置和数据路径。";

    [ObservableProperty]
    public partial string Summary { get; set; } = "等待扫描。";

    [ObservableProperty]
    public partial string ReadyText { get; set; } = "待刷新";

    [ObservableProperty]
    public partial string LastScanText { get; set; } = "尚未刷新";

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = "请选择左侧功能，或点击刷新重新检测。";

    [ObservableProperty]
    public partial string PrimaryInsight { get; set; } = "等待加载功能内容。";

    public ObservableCollection<FeatureMetricViewModel> Metrics { get; } = new();

    public ObservableCollection<FeatureWorkflowViewModel> Workflows { get; } = new();

    public ObservableCollection<FeatureResourceViewModel> Resources { get; } = new();

    public ObservableCollection<FeaturePathCheckViewModel> PathChecks { get; } = new();

    public ObservableCollection<FeatureActionViewModel> Actions { get; } = new();

    public FeaturePageViewModel()
        : this(WindowsAppPaths.Create())
    {
    }

    public FeaturePageViewModel(WindowsAppPaths paths)
        : this(paths, new WindowsFeatureScanner(paths))
    {
    }

    public FeaturePageViewModel(WindowsFeatureScanner scanner)
        : this(WindowsAppPaths.Create(), scanner)
    {
    }

    private FeaturePageViewModel(WindowsAppPaths paths, WindowsFeatureScanner scanner)
    {
        this.paths = paths ?? throw new ArgumentNullException(nameof(paths));
        this.scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
    }

    public void Load(AppSectionId section)
    {
        Section = section == AppSectionId.Dashboard
            ? AppSectionId.Subscriptions
            : section;

        RefreshWithMessage("已载入功能详情并完成本机路径检测。");
    }

    public async Task ExecuteActionAsync(FeatureActionViewModel action)
    {
        ArgumentNullException.ThrowIfNull(action);

        try
        {
            switch (action.Kind)
            {
                case WindowsFeatureActionKind.Refresh:
                    RefreshWithMessage("已刷新本机路径检测。");
                    break;
                case WindowsFeatureActionKind.OpenDirectory:
                case WindowsFeatureActionKind.OpenFile:
                    OpenTarget(action);
                    break;
                case WindowsFeatureActionKind.CopyDiagnostics:
                    CopyDiagnosticsToClipboard();
                    break;
                case WindowsFeatureActionKind.SaveSettings:
                    await SaveDefaultSettingsAsync(action).ConfigureAwait(true);
                    break;
                default:
                    StatusMessage = $"暂不支持的操作：{action.Label}";
                    break;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"操作失败：{ex.Message}";
        }
    }

    private void RefreshWithMessage(string message)
    {
        var status = scanner.Scan(Section);
        Apply(status);
        StatusMessage = message;
    }

    private void Apply(WindowsFeatureStatus status)
    {
        var content = FeatureSectionModuleRegistry.Resolve(status.Section).Create(status, paths);

        Title = status.Title;
        Description = status.Description;
        Summary = status.Summary;
        ReadyText = status.ReadyText;
        LastScanText = $"上次刷新：{DateTimeOffset.Now.LocalDateTime:yyyy-MM-dd HH:mm}";
        PrimaryInsight = content.PrimaryInsight;

        Metrics.Clear();
        foreach (var metric in content.Metrics)
        {
            Metrics.Add(FeatureMetricViewModel.From(metric));
        }

        Workflows.Clear();
        foreach (var workflow in content.Workflows)
        {
            Workflows.Add(FeatureWorkflowViewModel.From(workflow));
        }

        Resources.Clear();
        foreach (var resource in content.Resources)
        {
            Resources.Add(FeatureResourceViewModel.From(resource));
        }

        PathChecks.Clear();
        foreach (var check in status.PathChecks)
        {
            PathChecks.Add(FeaturePathCheckViewModel.From(check));
        }

        Actions.Clear();
        foreach (var action in status.Actions)
        {
            Actions.Add(FeatureActionViewModel.From(action));
        }
    }

    private void OpenTarget(FeatureActionViewModel action)
    {
        if (string.IsNullOrWhiteSpace(action.TargetPath))
        {
            StatusMessage = $"操作失败：{action.Label} 没有关联路径。";
            return;
        }

        var targetPath = Environment.ExpandEnvironmentVariables(action.TargetPath);
        if (action.IsDirectory)
        {
            EnsureDirectoryTarget(targetPath, action.CanCreate);
            StartShellOpen(targetPath);
            RefreshWithMessage($"已打开目录：{targetPath}");
            return;
        }

        EnsureFileTarget(targetPath, action.CanCreate);
        StartShellOpen(targetPath);
        RefreshWithMessage($"已打开配置：{targetPath}");
    }

    private static void EnsureDirectoryTarget(string targetPath, bool canCreate)
    {
        if (Directory.Exists(targetPath))
        {
            return;
        }

        if (!canCreate)
        {
            throw new DirectoryNotFoundException($"目录不存在：{targetPath}");
        }

        Directory.CreateDirectory(targetPath);
    }

    private static void EnsureFileTarget(string targetPath, bool canCreate)
    {
        if (File.Exists(targetPath))
        {
            return;
        }

        if (!canCreate)
        {
            throw new FileNotFoundException($"配置文件不存在：{targetPath}", targetPath);
        }

        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(targetPath, "{}" + Environment.NewLine, Encoding.UTF8);
    }

    private static void StartShellOpen(string targetPath)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = targetPath,
            UseShellExecute = true
        });

        if (process is null)
        {
            throw new InvalidOperationException($"Windows 未能打开路径：{targetPath}");
        }
    }

    private async Task SaveDefaultSettingsAsync(FeatureActionViewModel action)
    {
        if (string.IsNullOrWhiteSpace(action.TargetPath))
        {
            StatusMessage = "操作失败：保存偏好设置缺少目标文件。";
            return;
        }

        var targetPath = Environment.ExpandEnvironmentVariables(action.TargetPath);
        var store = new JsonSettingsStore(targetPath);
        await store.SaveAsync(AppSettings.Default).ConfigureAwait(true);
        RefreshWithMessage($"已保存默认偏好设置：{targetPath}");
    }

    private void CopyDiagnosticsToClipboard()
    {
        var package = new DataPackage();
        package.SetText(BuildDiagnostics());
        Clipboard.SetContent(package);
        Clipboard.Flush();
        StatusMessage = "已复制诊断信息到剪贴板。";
    }

    private string BuildDiagnostics()
    {
        var builder = new StringBuilder();
        builder.AppendLine("AIUsage Windows 功能诊断");
        builder.AppendLine($"功能：{Title}");
        builder.AppendLine($"状态：{ReadyText}");
        builder.AppendLine($"说明：{Summary}");
        builder.AppendLine($"刷新：{LastScanText}");
        builder.AppendLine();
        builder.AppendLine("路径检测：");

        foreach (var check in PathChecks)
        {
            builder.AppendLine($"- {check.Label} [{check.StateText}] {check.TargetPath}");
        }

        return builder.ToString();
    }
}

public sealed record FeatureMetricViewModel(
    string Label,
    string Value,
    string Description)
{
    public static FeatureMetricViewModel From(WindowsFeatureMetric metric)
    {
        return new FeatureMetricViewModel(metric.Label, metric.Value, metric.Description);
    }
}

public sealed record FeatureWorkflowViewModel(
    string Title,
    string Detail,
    string StateText)
{
    public static FeatureWorkflowViewModel From(WindowsFeatureWorkflow workflow)
    {
        return new FeatureWorkflowViewModel(workflow.Title, workflow.Detail, workflow.StateText);
    }
}

public sealed record FeatureResourceViewModel(
    string Label,
    string TargetPath,
    string KindText)
{
    public static FeatureResourceViewModel From(WindowsFeatureResource resource)
    {
        return new FeatureResourceViewModel(resource.Label, resource.Path, resource.KindText);
    }
}

public sealed record FeaturePathCheckViewModel(
    string Label,
    string TargetPath,
    string StateText,
    string TypeText,
    string ImportanceText,
    string StateGlyph)
{
    public static FeaturePathCheckViewModel From(WindowsPathCheck check)
    {
        return new FeaturePathCheckViewModel(
            check.Label,
            check.Path,
            check.StateText,
            check.IsDirectory ? "目录" : "文件",
            check.IsRequired ? "必需" : "可选",
            check.Exists ? "\uE930" : check.IsRequired ? "\uE711" : "\uE9CE");
    }
}

public sealed record FeatureActionViewModel(
    string Label,
    string Description,
    WindowsFeatureActionKind Kind,
    string? TargetPath,
    bool IsDirectory,
    bool CanCreate,
    string IconGlyph)
{
    public static FeatureActionViewModel From(WindowsFeatureAction action)
    {
        return new FeatureActionViewModel(
            action.Label,
            action.Description,
            action.Kind,
            action.TargetPath,
            action.IsDirectory,
            action.CanCreate,
            IconFor(action.Kind));
    }

    private static string IconFor(WindowsFeatureActionKind kind)
    {
        return kind switch
        {
            WindowsFeatureActionKind.Refresh => "\uE72C",
            WindowsFeatureActionKind.OpenDirectory => "\uE8B7",
            WindowsFeatureActionKind.OpenFile => "\uE8A5",
            WindowsFeatureActionKind.SaveSettings => "\uE74E",
            WindowsFeatureActionKind.CopyDiagnostics => "\uE8C8",
            _ => "\uE10F"
        };
    }
}
