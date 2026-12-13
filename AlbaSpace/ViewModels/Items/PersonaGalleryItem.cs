using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AlbaSpace.ViewModels;

public sealed class PersonaGalleryItem : ObservableObject
{
    private string _name = string.Empty;
    private string _subtitle = string.Empty;
    private string _description = string.Empty;
    private string _initials = "П";
    private string _avatarPath = string.Empty;
    private Bitmap? _avatarBitmap;
    private bool _isActive;

    public string Name
    {
        get => _name;
        set
        {
            if (SetProperty(ref _name, value))
                OnPropertyChanged(nameof(Initials));
        }
    }

    public string Subtitle { get => _subtitle; set => SetProperty(ref _subtitle, value); }
    public string Description { get => _description; set => SetProperty(ref _description, value); }
    public string Initials { get => _initials; set => SetProperty(ref _initials, value); }
    public string AvatarPath { get => _avatarPath; set => SetProperty(ref _avatarPath, value); }
    public bool IsAddCard { get; init; }
    public bool IsActive { get => _isActive; set => SetProperty(ref _isActive, value); }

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
}
