using AIUsage.Core.Models;

namespace AIUsage.Windows.ViewModels;

public sealed record NavigationItemViewModel(
    AppSectionId Section,
    string Title,
    string IconGlyph,
    string? Group,
    bool IsHideable)
{
    public string SectionKey => Section.ToString();

    public string ToolTip => string.IsNullOrWhiteSpace(Group)
        ? Title
        : $"{Title} - {Group}";
}
