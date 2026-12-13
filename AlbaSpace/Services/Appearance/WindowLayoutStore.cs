using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace AlbaSpace.Services;

/// <summary>Сохранённые размеры и смещение окна между запусками приложения.</summary>
public sealed record SavedWindowLayout(
    double Width,
    double Height,
    double OffsetX = 0,
    double OffsetY = 0,
    bool IsMaximized = false,
    bool HasPosition = false);

/// <summary>Хранилище пользовательских размеров и позиций всех окон в LocalApplicationData.</summary>
public static class WindowLayoutStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AlbaSpace",
        "window-layouts.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static readonly object Sync = new();
    private static Dictionary<string, SavedWindowLayout>? _cache;

    public static SavedWindowLayout? TryGet(string windowKey)
    {
        if (string.IsNullOrWhiteSpace(windowKey))
            return null;

        lock (Sync)
        {
            var store = EnsureLoadedLocked();
            if (!store.TryGetValue(windowKey, out var layout) || !IsValid(layout))
                return null;

            return layout;
        }
    }

    public static void Save(string windowKey, SavedWindowLayout layout)
    {
        if (string.IsNullOrWhiteSpace(windowKey) || !IsValid(layout))
            return;

        lock (Sync)
        {
            var store = EnsureLoadedLocked();
            store[windowKey] = layout;
            PersistLocked(store);
        }
    }

    public static void Remove(string windowKey)
    {
        if (string.IsNullOrWhiteSpace(windowKey))
            return;

        lock (Sync)
        {
            var store = EnsureLoadedLocked();
            if (store.Remove(windowKey))
                PersistLocked(store);
        }
    }

    private static bool IsValid(SavedWindowLayout layout) =>
        double.IsFinite(layout.Width) && layout.Width > 0 &&
        double.IsFinite(layout.Height) && layout.Height > 0 &&
        double.IsFinite(layout.OffsetX) &&
        double.IsFinite(layout.OffsetY);

    private static Dictionary<string, SavedWindowLayout> EnsureLoadedLocked()
    {
        if (_cache is not null)
            return _cache;

        _cache = new Dictionary<string, SavedWindowLayout>(StringComparer.OrdinalIgnoreCase);

        try
        {
            if (File.Exists(FilePath))
            {
                var raw = JsonSerializer.Deserialize<Dictionary<string, SavedWindowLayout>>(
                    File.ReadAllText(FilePath),
                    JsonOptions);

                if (raw is not null)
                {
                    foreach (var pair in raw)
                    {
                        if (!string.IsNullOrWhiteSpace(pair.Key) && IsValid(pair.Value))
                            _cache[pair.Key] = pair.Value;
                    }
                }
            }
        }
        catch
        {
            // Повреждённый файл геометрии окон не должен мешать запуску приложения.
        }

        return _cache;
    }

    private static void PersistLocked(Dictionary<string, SavedWindowLayout> store)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(store, JsonOptions));
        }
        catch
        {
            // Сохранение размеров окон не критично.
        }
    }
}
