using AlbaSpace.Models;

namespace AlbaSpace.ViewModels;

public enum PromptWorkspaceViewMode
{
    Accordion,
    CategoryTray
}

public enum PromptSearchScope
{
    Metadata,
    PromptText
}

public sealed record PromptRoleOption(PromptItemRole Role, string Label);
public sealed record PromptGroupModeOption(PromptGroupMode Mode, string Label);
public sealed record PromptInjectionPositionOption(int Position, string Label);
