namespace AIUsage.Tests;

public sealed class WindowsFeatureModuleTests
{
    [Fact]
    public void RegistryProvidesChineseModulesForEveryFeaturePage()
    {
        var expectedSections = AppSection.DefaultNavigation
            .Select(section => section.Id)
            .Where(section => section is not AppSectionId.Dashboard and not AppSectionId.Settings)
            .ToArray();

        foreach (var section in expectedSections)
        {
            var module = FeatureSectionModuleRegistry.Resolve(section);
            var content = module.Create(EmptyStatus(section), TestPaths());

            Assert.Equal(section, module.Section);
            Assert.NotEqual("GenericFeatureSectionModule", module.GetType().Name);
            Assert.DoesNotContain("Dashboard", content.PrimaryInsight);
            Assert.NotEmpty(content.Metrics);
            Assert.NotEmpty(content.Workflows);
        }
    }

    [Fact]
    public void ApiProvidersModuleUsesChineseUserFacingCopy()
    {
        var paths = TestPaths();
        var content = FeatureSectionModuleRegistry
            .Resolve(AppSectionId.ApiProviders)
            .Create(
                StatusWithChecks(
                    AppSectionId.ApiProviders,
                    new[]
                    {
                        new WindowsPathCheck("设置文件", paths.SettingsFile, Exists: false, IsDirectory: false, IsRequired: false),
                        new WindowsPathCheck("凭据文件", paths.CredentialsFile, Exists: false, IsDirectory: false, IsRequired: false)
                    },
                    new[]
                    {
                        new WindowsFeatureAction("打开配置文件", paths.SettingsFile, WindowsFeatureActionKind.OpenFile, paths.SettingsFile, CanCreate: true),
                        new WindowsFeatureAction("复制诊断", "复制当前功能区路径和状态。", WindowsFeatureActionKind.CopyDiagnostics)
                    }),
                paths);

        var userFacingCopy = Flatten(content);

        Assert.DoesNotContain("API Provider", userFacingCopy);
        Assert.DoesNotContain("base URL", userFacingCopy);
        Assert.DoesNotContain("Provider 连接失败", userFacingCopy);
    }

    [Fact]
    public void CallAnalyticsModuleUsesChineseMetricLabels()
    {
        var paths = TestPaths();
        var content = FeatureSectionModuleRegistry
            .Resolve(AppSectionId.CallAnalytics)
            .Create(
                StatusWithChecks(
                    AppSectionId.CallAnalytics,
                    new[]
                    {
                        new WindowsPathCheck("代理日志目录", paths.LogsDirectory, Exists: false, IsDirectory: true, IsRequired: false),
                        new WindowsPathCheck("用量归档目录", paths.UsageArchiveDirectory, Exists: false, IsDirectory: true, IsRequired: false)
                    },
                    new[]
                    {
                        new WindowsFeatureAction("打开目录", paths.LogsDirectory, WindowsFeatureActionKind.OpenDirectory, paths.LogsDirectory, IsDirectory: true, CanCreate: true),
                        new WindowsFeatureAction("复制诊断", "复制当前功能区路径和状态。", WindowsFeatureActionKind.CopyDiagnostics)
                    }),
                paths);

        Assert.DoesNotContain(content.Metrics, metric => metric.Label == "logs");
        Assert.DoesNotContain(content.Metrics, metric => metric.Label == "usage-archive");
    }

    [Fact]
    public void InboxModuleUsesMessagesCopyInsteadOfOldInboxName()
    {
        var paths = TestPaths();
        var content = FeatureSectionModuleRegistry
            .Resolve(AppSectionId.Inbox)
            .Create(
                StatusWithChecks(
                    AppSectionId.Inbox,
                    new[]
                    {
                        new WindowsPathCheck("AIUsage 设置目录", paths.SettingsDirectory, Exists: true, IsDirectory: true, IsRequired: false),
                        new WindowsPathCheck("账号资料目录", paths.ProfilesDirectory, Exists: true, IsDirectory: true, IsRequired: false),
                        new WindowsPathCheck("日志目录", paths.LogsDirectory, Exists: true, IsDirectory: true, IsRequired: false)
                    },
                    new[]
                    {
                        new WindowsFeatureAction("复制诊断", "复制当前功能区路径和状态。", WindowsFeatureActionKind.CopyDiagnostics)
                    }),
                paths);

        var userFacingCopy = Flatten(content);

        Assert.Contains("消息", userFacingCopy);
        Assert.DoesNotContain("收件箱", userFacingCopy);
    }

    private static WindowsFeatureStatus EmptyStatus(AppSectionId section) =>
        new(
            section,
            WindowsFeatureScanner.TitleFor(section),
            "测试描述",
            "测试摘要",
            true,
            Array.Empty<WindowsPathCheck>(),
            Array.Empty<WindowsFeatureAction>());

    private static WindowsFeatureStatus StatusWithChecks(
        AppSectionId section,
        IReadOnlyList<WindowsPathCheck> checks,
        IReadOnlyList<WindowsFeatureAction> actions) =>
        new(
            section,
            WindowsFeatureScanner.TitleFor(section),
            "测试描述",
            "测试摘要",
            true,
            checks,
            actions);

    private static WindowsAppPaths TestPaths()
    {
        var root = Path.Combine(Path.GetTempPath(), "AIUsageFeatureModuleTests");
        return WindowsAppPaths.Create("AIUsage.Tests", root, root, root);
    }

    private static string Flatten(WindowsFeatureContent content)
    {
        var builder = new StringBuilder(content.PrimaryInsight);

        foreach (var metric in content.Metrics)
        {
            builder.AppendLine(metric.Label);
            builder.AppendLine(metric.Value);
            builder.AppendLine(metric.Description);
        }

        foreach (var workflow in content.Workflows)
        {
            builder.AppendLine(workflow.Title);
            builder.AppendLine(workflow.Detail);
            builder.AppendLine(workflow.StateText);
        }

        foreach (var resource in content.Resources)
        {
            builder.AppendLine(resource.Label);
            builder.AppendLine(resource.KindText);
        }

        return builder.ToString();
    }
}
