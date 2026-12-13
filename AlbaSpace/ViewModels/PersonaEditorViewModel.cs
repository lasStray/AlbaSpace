using System;
using System.IO;
using System.Threading.Tasks;
using AlbaSpace.Services;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

public sealed partial class PersonaEditorViewModel : ObservableObject
{
    private readonly Func<PersonaGalleryItem, string, string, string, string, Task<string?>> _onSaveAsync;
    private PersonaGalleryItem? _targetPersona;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _subtitle = string.Empty;

    [ObservableProperty]
    private string _description = string.Empty;

    [ObservableProperty]
    private string _avatarPath = string.Empty;

    [ObservableProperty]
    private Bitmap? _avatarBitmap;

    [ObservableProperty]
    private string _validationError = string.Empty;

    [ObservableProperty]
    private bool _isSaving;

    public PersonaEditorViewModel(
        Func<PersonaGalleryItem, string, string, string, string, Task<string?>> onSaveAsync)
    {
        _onSaveAsync = onSaveAsync;
    }

    public bool HasAvatar => AvatarBitmap is not null;
    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationError);

    public string DescriptionTokensLabel
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Description))
                return "0 токенов";

            var tokens = (int)Math.Ceiling(Description.Trim().Length / 3.5);
            return $"≈ {tokens:N0} токенов";
        }
    }

    partial void OnNameChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value) && HasValidationError)
            ValidationError = string.Empty;
    }

    partial void OnDescriptionChanged(string value) => OnPropertyChanged(nameof(DescriptionTokensLabel));
    partial void OnAvatarBitmapChanged(Bitmap? value) => OnPropertyChanged(nameof(HasAvatar));
    partial void OnValidationErrorChanged(string value) => OnPropertyChanged(nameof(HasValidationError));

    public void Open(PersonaGalleryItem persona, string? fallbackDescription = null)
    {
        ReleasePreviewBitmap();
        _targetPersona = persona;
        Name = persona.Name;
        Subtitle = persona.Subtitle;
        Description = !string.IsNullOrWhiteSpace(persona.Description)
            ? persona.Description
            : (fallbackDescription ?? string.Empty);
        AvatarPath = persona.AvatarPath;
        AvatarBitmap = LocalMediaStorageService.TryLoadBitmap(persona.AvatarPath);
        ValidationError = string.Empty;
        IsOpen = true;
    }

    public void SetAvatar(string path)
    {
        try
        {
            var bitmap = LocalMediaStorageService.TryLoadBitmap(path)
                ?? throw new InvalidDataException("Не удалось открыть выбранное изображение.");

            var previous = AvatarBitmap;
            AvatarPath = path;
            AvatarBitmap = bitmap;
            previous?.Dispose();
            ValidationError = string.Empty;
        }
        catch (Exception ex)
        {
            ValidationError = $"Ошибка загрузки аватара: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ClearAvatar()
    {
        AvatarPath = string.Empty;
        ReleasePreviewBitmap();
    }

    [RelayCommand]
    private void Close()
    {
        IsOpen = false;
        _targetPersona = null;
        ValidationError = string.Empty;
        ReleasePreviewBitmap();
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving || _targetPersona is null)
            return;

        var trimmedName = Name.Trim();
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            ValidationError = "Укажите имя персоны.";
            return;
        }

        IsSaving = true;
        ValidationError = string.Empty;
        try
        {
            var error = await _onSaveAsync(
                _targetPersona,
                trimmedName,
                Subtitle.Trim(),
                Description.Trim(),
                AvatarPath.Trim());

            if (!string.IsNullOrWhiteSpace(error))
            {
                ValidationError = error;
                return;
            }

            Close();
        }
        catch (Exception ex)
        {
            ValidationError = $"Ошибка сохранения персоны: {ex.Message}";
        }
        finally
        {
            IsSaving = false;
        }
    }

    private void ReleasePreviewBitmap()
    {
        var previous = AvatarBitmap;
        AvatarBitmap = null;
        previous?.Dispose();
    }
}
