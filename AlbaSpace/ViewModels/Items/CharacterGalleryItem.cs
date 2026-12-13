using AlbaSpace.Models;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.ViewModels;

public sealed class CharacterGalleryItem : ObservableObject
{
    private string _name = string.Empty;
    private string _initials = "AS";
    private Bitmap? _avatarBitmap;
    private int _tokenCount;
    private int _chatCount;
    private Chat _latestChat = null!;

    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string Initials { get => _initials; set => SetProperty(ref _initials, value); }
    public bool IsAddCard { get; init; }
    private bool _isMain;
    public bool IsMain { get => _isMain; set => SetProperty(ref _isMain, value); }
    public Bitmap? AvatarBitmap
    {
        get => _avatarBitmap;
        set
        {
            if (SetProperty(ref _avatarBitmap, value))
                OnPropertyChanged(nameof(HasAvatar));
        }
    }
    public bool HasAvatar => AvatarBitmap is not null;
    public int TokenCount { get => _tokenCount; set => SetProperty(ref _tokenCount, value); }
    public int ChatCount { get => _chatCount; set => SetProperty(ref _chatCount, value); }
    public Chat LatestChat { get => _latestChat; set => SetProperty(ref _latestChat, value); }
}
