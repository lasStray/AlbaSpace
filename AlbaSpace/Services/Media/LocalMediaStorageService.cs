using System;
using System.IO;
using Avalonia.Media.Imaging;

namespace AlbaSpace.Services;

/// <summary>Загрузка и локальное копирование изображений аватаров пользователей и персонажей.</summary>
public static class LocalMediaStorageService
{
    public static Bitmap? TryLoadBitmap(string? path, int maxDecodeWidth = 512)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        try
        {
            using var stream = File.OpenRead(path);
            return maxDecodeWidth > 0
                ? Bitmap.DecodeToWidth(stream, maxDecodeWidth)
                : new Bitmap(stream);
        }
        catch
        {
            return null;
        }
    }

    private static string GetAvatarDirectory(string category) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AlbaSpace", "avatars", category);

    private static bool IsStoredAvatarPath(string? path, string category)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var directory = Path.GetFullPath(GetAvatarDirectory(category))
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(path);
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        return fullPath.StartsWith(directory, comparison);
    }

    private static bool IsSupportedAvatarExtension(string extension) =>
        extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".webp", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase);

    public static string StoreAvatarImage(string sourcePath, string category)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            throw new FileNotFoundException("Выбранный файл изображения не найден.", sourcePath);

        var fullSourcePath = Path.GetFullPath(sourcePath);
        if (IsStoredAvatarPath(fullSourcePath, category))
            return fullSourcePath;

        var extension = Path.GetExtension(fullSourcePath);
        if (!IsSupportedAvatarExtension(extension))
            throw new InvalidDataException("Выберите изображение PNG, JPG, WEBP или BMP.");

        var avatarDirectory = GetAvatarDirectory(category);
        Directory.CreateDirectory(avatarDirectory);
        var storedPath = Path.Combine(avatarDirectory, $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}");
        File.Copy(fullSourcePath, storedPath);
        return storedPath;
    }

    public static string PersistExistingAvatar(string? sourcePath, string category)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) ||
            !File.Exists(sourcePath) ||
            IsStoredAvatarPath(sourcePath, category))
        {
            return sourcePath ?? string.Empty;
        }

        if (!IsSupportedAvatarExtension(Path.GetExtension(sourcePath)))
            return sourcePath;

        var bitmap = TryLoadBitmap(sourcePath);
        if (bitmap is null)
            return sourcePath;

        bitmap.Dispose();
        return StoreAvatarImage(sourcePath, category);
    }
}
