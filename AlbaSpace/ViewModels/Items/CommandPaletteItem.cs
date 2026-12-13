using AlbaSpace.Models;

namespace AlbaSpace.ViewModels;

public class CommandPaletteItem
{
    public string IconAsset { get; set; } = "avares://AlbaSpace/Assets/Icons/dev/arrow-left-right.svg";
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string Shortcut { get; set; } = string.Empty;
    public string ActionKey { get; set; } = string.Empty;
    public Chat? TargetChat { get; set; }
}
