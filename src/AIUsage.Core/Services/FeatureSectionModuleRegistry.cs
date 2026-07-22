using System.Reflection;
using AIUsage.Core.Models;

namespace AIUsage.Core.Services;

public interface IFeatureSectionModule
{
    AppSectionId Section { get; }

    WindowsFeatureContent Create(WindowsFeatureStatus status, WindowsAppPaths paths);
}

public static class FeatureSectionModuleRegistry
{
    private static readonly Lazy<IReadOnlyDictionary<AppSectionId, IFeatureSectionModule>> Modules = new(DiscoverModules);

    public static IFeatureSectionModule Resolve(AppSectionId section) =>
        Modules.Value.TryGetValue(section, out var module)
            ? module
            : new GenericFeatureSectionModule(section);

    private static IReadOnlyDictionary<AppSectionId, IFeatureSectionModule> DiscoverModules()
    {
        return typeof(FeatureSectionModuleRegistry).Assembly
            .GetTypes()
            .Where(type => type is { IsAbstract: false, IsClass: true })
            .Where(type => typeof(IFeatureSectionModule).IsAssignableFrom(type))
            .Where(type => type.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes) is not null)
            .Select(type => (IFeatureSectionModule?)Activator.CreateInstance(type, nonPublic: true))
            .OfType<IFeatureSectionModule>()
            .GroupBy(module => module.Section)
            .ToDictionary(group => group.Key, group => group.First());
    }
}

internal sealed class GenericFeatureSectionModule(AppSectionId section) : IFeatureSectionModule
{
    public AppSectionId Section { get; } = section;

    public WindowsFeatureContent Create(WindowsFeatureStatus status, WindowsAppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(paths);

        var foundCount = status.PathChecks.Count(check => check.Exists);
        var requiredMissingCount = status.PathChecks.Count(check => check.IsRequired && !check.Exists);

        return new WindowsFeatureContent(
            $"{status.Title} 已接入 Windows 本机路径检测，可继续打开目录、配置文件或复制诊断信息。",
            new[]
            {
                new WindowsFeatureMetric("路径", $"{foundCount}/{status.PathChecks.Count}", "已找到的配置或数据路径"),
                new WindowsFeatureMetric("必需项", requiredMissingCount == 0 ? "正常" : $"{requiredMissingCount} 项缺失", "影响该功能可用性的关键路径"),
                new WindowsFeatureMetric("操作", $"{status.Actions.Count}", "当前页面可执行的本机操作")
            },
            new[]
            {
                new WindowsFeatureWorkflow("刷新检测", "重新扫描 Windows 用户目录和 AIUsage 工作目录。", "可执行"),
                new WindowsFeatureWorkflow("打开本机资源", "根据扫描结果打开对应目录或配置文件。", status.PathChecks.Count == 0 ? "无路径" : "可执行")
            },
            status.PathChecks
                .Select(check => new WindowsFeatureResource(check.Label, check.Path, check.IsDirectory ? "目录" : "文件"))
                .ToArray());
    }
}
