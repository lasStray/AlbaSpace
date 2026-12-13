using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AlbaSpace.Services;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private static readonly string PersonasFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AlbaSpace",
        "personas.json");

    private static readonly JsonSerializerOptions PersonasJsonOptions = new()
    {
        WriteIndented = true
    };

    private bool _isSyncingPersona;

    private sealed record PersonaStorageRecord(string Name, string Subtitle, string AvatarPath, bool IsActive, string Description = "");

    private void InitializePersonaGallery(bool syncWithSettingsAvatar)
    {
        var records = LoadPersonaRecords();
        if (records.Count == 0)
        {
            records =
            [
                new PersonaStorageRecord("Алекс", "Основная персона", string.Empty, true),
                new PersonaStorageRecord("Инкогнито", "Нейтральный наблюдатель", string.Empty, false),
                new PersonaStorageRecord("Рассказчик", "От третьего лица", string.Empty, false)
            ];
        }

        var activeRecord = records.FirstOrDefault(r => r.IsActive)
            ?? records.FirstOrDefault(r => string.Equals(r.Name, ActivePersonaName, StringComparison.OrdinalIgnoreCase))
            ?? records[0];

        var items = new List<PersonaGalleryItem>(records.Count + 1);
        var changed = false;

        foreach (var record in records)
        {
            var isActive = ReferenceEquals(record, activeRecord);
            var avatarPath = LocalMediaStorageService.PersistExistingAvatar(record.AvatarPath, "user");
            if (!string.Equals(avatarPath, record.AvatarPath, StringComparison.OrdinalIgnoreCase))
                changed = true;

            Bitmap? avatarBitmap;
            if (isActive && syncWithSettingsAvatar && string.IsNullOrWhiteSpace(avatarPath) && !string.IsNullOrWhiteSpace(UserAvatarPath))
            {
                avatarPath = UserAvatarPath;
                avatarBitmap = UserAvatarBitmap;
                changed = true;
            }
            else if (isActive && !string.IsNullOrWhiteSpace(avatarPath) &&
                     string.Equals(avatarPath, UserAvatarPath, StringComparison.OrdinalIgnoreCase) &&
                     UserAvatarBitmap is not null)
            {
                avatarBitmap = UserAvatarBitmap;
            }
            else
            {
                avatarBitmap = LocalMediaStorageService.TryLoadBitmap(avatarPath);
            }

            items.Add(new PersonaGalleryItem
            {
                Name = record.Name,
                Subtitle = record.Subtitle,
                Description = record.Description ?? string.Empty,
                Initials = ComputePersonaInitials(record.Name),
                AvatarPath = avatarPath,
                AvatarBitmap = avatarBitmap,
                IsActive = isActive
            });
        }

        items.Add(new PersonaGalleryItem
        {
            Name = "Добавить персону",
            IsAddCard = true
        });

        PersonaGalleryItems.Clear();
        foreach (var item in items)
            PersonaGalleryItems.Add(item);

        _isSyncingPersona = true;
        try
        {
            ActivePersonaName = activeRecord.Name;
            ChatMacroProcessor.UserName = activeRecord.Name;
            if (syncWithSettingsAvatar)
            {
                var activeItem = items.First(i => i.IsActive);
                UserAvatarPath = activeItem.AvatarPath;
                UserAvatarBitmap = activeItem.AvatarBitmap;
            }
        }
        finally
        {
            _isSyncingPersona = false;
        }

        if (changed)
            SavePersonaRecords();
    }

    public async Task SelectPersonaItemAsync(PersonaGalleryItem? item, bool closePanel = true)
    {
        if (item is null || item.IsAddCard)
            return;

        ApplyActivePersona(item);

        if (closePanel)
            IsSectionPanelOpen = false;

        SavePersonaRecords();
        await PersistActivePersonaAvatarAsync();
        StatusMessage = $"Активная персона: {item.Name}";
    }

    private void SelectPersonaByName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return;

        var trimmed = name.Trim();
        var match = PersonaGalleryItems.FirstOrDefault(p =>
            !p.IsAddCard && string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase));

        if (match is not null)
        {
            _ = SelectPersonaItemAsync(match, closePanel: true);
            return;
        }

        ActivePersonaName = trimmed;
        IsSectionPanelOpen = false;
        StatusMessage = $"Активная персона: {trimmed}";
    }

    private void SyncActivePersonaState()
    {
        ChatMacroProcessor.UserName = ActivePersonaName;
        if (_isSyncingPersona)
            return;

        foreach (var persona in PersonaGalleryItems)
        {
            if (persona.IsAddCard)
                continue;

            persona.IsActive = string.Equals(persona.Name, ActivePersonaName, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void SyncActivePersonaAvatar(string storedPath, Bitmap bitmap)
    {
        var active = PersonaGalleryItems.FirstOrDefault(p => !p.IsAddCard && p.IsActive);
        if (active is null)
            return;

        active.AvatarPath = storedPath;
        active.AvatarBitmap = bitmap;
        SavePersonaRecords();
    }

    public async Task SetPersonaAvatarAsync(PersonaGalleryItem? item, string path)
    {
        if (item is null || item.IsAddCard)
            return;

        try
        {
            var storedPath = LocalMediaStorageService.StoreAvatarImage(path, "user");
            var bitmap = LocalMediaStorageService.TryLoadBitmap(storedPath)
                ?? throw new InvalidDataException("Не удалось прочитать выбранное изображение.");

            item.AvatarPath = storedPath;
            item.AvatarBitmap = bitmap;
            SavePersonaRecords();

            if (item.IsActive)
            {
                UserAvatarPath = storedPath;
                UserAvatarBitmap = bitmap;
                ChatAvatarPreviewBitmap = null;
                await PersistActivePersonaAvatarAsync();
            }

            StatusMessage = $"Портрет персоны «{item.Name}» обновлён";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка загрузки аватара: {ex.Message}";
        }
    }

    [RelayCommand]
    private void AddPersona()
    {
        var name = GenerateUniquePersonaName("Новая персона");
        var persona = new PersonaGalleryItem
        {
            Name = name,
            Subtitle = "Пользовательская персона",
            Initials = ComputePersonaInitials(name)
        };

        InsertPersonaBeforeAddCard(persona);
        SavePersonaRecords();
        StatusMessage = $"Добавлена персона «{name}»";
    }

    [RelayCommand]
    private void EditPersona(PersonaGalleryItem? item)
    {
        if (item is null || item.IsAddCard)
            return;

        PersonaEditor.Open(item);
    }

    [RelayCommand]
    private void EditActivePersona()
    {
        var active = PersonaGalleryItems.FirstOrDefault(p => !p.IsAddCard && p.IsActive)
            ?? PersonaGalleryItems.FirstOrDefault(p => !p.IsAddCard);
        if (active is null)
            return;

        PersonaEditor.Open(active);
    }

    private async Task<string?> SaveEditedPersonaAsync(
        PersonaGalleryItem target,
        string name,
        string subtitle,
        string description,
        string avatarPath)
    {
        var duplicateExists = PersonaGalleryItems.Any(p =>
            !p.IsAddCard &&
            !ReferenceEquals(p, target) &&
            string.Equals(p.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
        if (duplicateExists)
            return $"Персона с именем «{name}» уже существует.";

        var storedAvatarPath = string.Empty;
        Bitmap? avatarBitmap = null;
        if (!string.IsNullOrWhiteSpace(avatarPath))
        {
            if (string.Equals(avatarPath, target.AvatarPath, StringComparison.OrdinalIgnoreCase) && target.AvatarBitmap is not null)
            {
                storedAvatarPath = target.AvatarPath;
                avatarBitmap = target.AvatarBitmap;
            }
            else
            {
                storedAvatarPath = LocalMediaStorageService.StoreAvatarImage(avatarPath, "user");
                avatarBitmap = LocalMediaStorageService.TryLoadBitmap(storedAvatarPath)
                    ?? throw new InvalidDataException("Не удалось прочитать выбранное изображение.");
            }
        }

        var previousDescription = target.Description;
        target.Name = name;
        target.Subtitle = subtitle;
        target.Description = description;
        target.Initials = ComputePersonaInitials(name);
        target.AvatarPath = storedAvatarPath;
        target.AvatarBitmap = avatarBitmap;

        if (target.IsActive)
        {
            _isSyncingPersona = true;
            try
            {
                ActivePersonaName = target.Name;
                ChatMacroProcessor.UserName = target.Name;
                UserAvatarPath = target.AvatarPath;
                UserAvatarBitmap = target.AvatarBitmap;
                ChatAvatarPreviewBitmap = null;
                if (string.IsNullOrWhiteSpace(SystemPrompt) ||
                    string.Equals(SystemPrompt.Trim(), previousDescription.Trim(), StringComparison.Ordinal))
                {
                    SystemPrompt = target.Description;
                }
            }
            finally
            {
                _isSyncingPersona = false;
            }

            await PersistActivePersonaAvatarAsync();
        }

        SavePersonaRecords();
        StatusMessage = $"Персона «{target.Name}» обновлена";
        return null;
    }

    [RelayCommand]
    private void DuplicatePersona(PersonaGalleryItem? source)
    {
        if (source is null || source.IsAddCard)
            return;

        var name = GenerateUniquePersonaName($"{source.Name} (копия)");
        var copy = new PersonaGalleryItem
        {
            Name = name,
            Subtitle = source.Subtitle,
            Description = source.Description,
            Initials = ComputePersonaInitials(name),
            AvatarPath = source.AvatarPath,
            AvatarBitmap = source.AvatarBitmap
        };

        InsertPersonaBeforeAddCard(copy);
        SavePersonaRecords();
        StatusMessage = $"Персона «{source.Name}» продублирована";
    }

    [RelayCommand]
    private async Task DeletePersonaAsync(PersonaGalleryItem? item)
    {
        if (item is null || item.IsAddCard)
            return;

        var realPersonas = PersonaGalleryItems.Where(p => !p.IsAddCard).ToList();
        if (realPersonas.Count <= 1)
        {
            StatusMessage = "Нельзя удалить последнюю персону";
            return;
        }

        var wasActive = item.IsActive;
        PersonaGalleryItems.Remove(item);

        if (wasActive)
        {
            var fallback = PersonaGalleryItems.First(p => !p.IsAddCard);
            ApplyActivePersona(fallback);
            await PersistActivePersonaAvatarAsync();
        }

        SavePersonaRecords();
        StatusMessage = $"Персона «{item.Name}» удалена";
    }

    private void ApplyActivePersona(PersonaGalleryItem target)
    {
        _isSyncingPersona = true;
        try
        {
            foreach (var persona in PersonaGalleryItems)
            {
                if (!persona.IsAddCard)
                    persona.IsActive = ReferenceEquals(persona, target);
            }

            ActivePersonaName = target.Name;
            ChatMacroProcessor.UserName = target.Name;
            UserAvatarPath = target.AvatarPath;
            UserAvatarBitmap = target.AvatarBitmap;
            ChatAvatarPreviewBitmap = null;
        }
        finally
        {
            _isSyncingPersona = false;
        }
    }

    private async Task PersistActivePersonaAvatarAsync()
    {
        try
        {
            await _db.SaveGenerationSettingsAsync(BuildGenerationSettings());
        }
        catch
        {
            // Ошибка сохранения в БД не должна блокировать переключение персоны в UI.
        }
    }

    private void InsertPersonaBeforeAddCard(PersonaGalleryItem item)
    {
        var addIndex = PersonaGalleryItems.Count - 1;
        if (addIndex >= 0 && PersonaGalleryItems[addIndex].IsAddCard)
            PersonaGalleryItems.Insert(addIndex, item);
        else
            PersonaGalleryItems.Add(item);
    }

    private string GenerateUniquePersonaName(string baseName)
    {
        var candidate = baseName;
        var suffix = 2;
        while (PersonaGalleryItems.Any(p => !p.IsAddCard && string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)))
        {
            candidate = $"{baseName} {suffix}";
            suffix++;
        }

        return candidate;
    }

    private static string ComputePersonaInitials(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            foreach (var ch in name.Trim())
            {
                if (char.IsLetterOrDigit(ch))
                    return char.ToUpperInvariant(ch).ToString();
            }
        }

        return "П";
    }

    private static List<PersonaStorageRecord> LoadPersonaRecords()
    {
        try
        {
            if (File.Exists(PersonasFilePath))
            {
                var json = File.ReadAllText(PersonasFilePath);
                var loaded = JsonSerializer.Deserialize<List<PersonaStorageRecord>>(json);
                if (loaded is { Count: > 0 })
                    return loaded.Where(r => !string.IsNullOrWhiteSpace(r.Name)).ToList();
            }
        }
        catch
        {
            // При повреждении файла используем набор персон по умолчанию.
        }

        return [];
    }

    private void SavePersonaRecords()
    {
        try
        {
            var directory = Path.GetDirectoryName(PersonasFilePath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var records = PersonaGalleryItems
                .Where(p => !p.IsAddCard)
                .Select(p => new PersonaStorageRecord(p.Name, p.Subtitle, p.AvatarPath, p.IsActive, p.Description))
                .ToList();

            File.WriteAllText(PersonasFilePath, JsonSerializer.Serialize(records, PersonasJsonOptions));
        }
        catch
        {
            // Игнорируем сбои локальной записи списка персон.
        }
    }
}
