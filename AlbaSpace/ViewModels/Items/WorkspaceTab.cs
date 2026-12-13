using AlbaSpace.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.ViewModels;

public partial class WorkspaceTab : ObservableObject
{
    public Chat Chat { get; }

    [ObservableProperty]
    private bool _isActive;

    public WorkspaceTab(Chat chat, bool isActive = false)
    {
        Chat = chat;
        _isActive = isActive;
    }
}
