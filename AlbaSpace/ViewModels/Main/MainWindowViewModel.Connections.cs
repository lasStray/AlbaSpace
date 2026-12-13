using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;
using AlbaSpace.Services;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    [RelayCommand]
    private void SelectProviderPreset(string? provider)
    {
        SelectedProviderKey = provider ?? "custom";
        switch (provider)
        {
            case "openai":
                BaseUrl = "https://api.openai.com/v1";
                if (string.IsNullOrWhiteSpace(ProfileName) || ProfileName.StartsWith("Профиль") || ProfileName.StartsWith("Основной")) ProfileName = "OpenAI";
                break;
            case "claude":
                BaseUrl = "https://api.anthropic.com/v1";
                if (string.IsNullOrWhiteSpace(ProfileName) || ProfileName.StartsWith("Профиль") || ProfileName.StartsWith("Основной")) ProfileName = "Claude";
                break;
            case "local":
                BaseUrl = "http://localhost:1234/v1";
                if (string.IsNullOrWhiteSpace(ProfileName) || ProfileName.StartsWith("Профиль") || ProfileName.StartsWith("Основной")) ProfileName = "Локальный сервер";
                break;
            case "openrouter":
                BaseUrl = "https://openrouter.ai/api/v1";
                if (string.IsNullOrWhiteSpace(ProfileName) || ProfileName.StartsWith("Профиль") || ProfileName.StartsWith("Основной")) ProfileName = "OpenRouter";
                break;
        }
    }

    [RelayCommand]
    private async Task PingEndpointAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(BaseUrl))
        {
            PingStatus = "Укажите URL";
            PingStatusColor = "#D97706";
            return;
        }

        IsBusy = true;
        PingStatus = "Проверка...";
        PingStatusColor = "#D97706";

        var sw = Stopwatch.StartNew();
        try
        {
            var models = await _llm.GetModelsAsync(new ConnectionProfile
            {
                BaseUrl = BaseUrl.Trim(),
                ApiKey = ApiKey.Trim()
            });
            sw.Stop();

            PingStatus = $"{sw.ElapsedMilliseconds} ms · {models.Count} мод.";
            PingStatusColor = "#16A34A";
        }
        catch (Exception ex)
        {
            sw.Stop();
            PingStatus = $"Ошибка ({sw.ElapsedMilliseconds} ms)";
            PingStatusColor = "#DC2626";
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }


    [RelayCommand]
    private async Task NewProfileAsync()
    {
        try
        {
            var newProfile = new ConnectionProfile
            {
                Name = $"Профиль {Profiles.Count + 1}",
                BaseUrl = string.Empty,
                ApiKey = string.Empty,
                ModelName = null,
                IsActive = true
            };

            await _db.SaveProfileAsync(newProfile);
            await _db.SetActiveProfileAsync(newProfile.Id);

            Profiles.Add(newProfile);
            SelectedProfile = newProfile;
            StatusMessage = "Создан новый профиль";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка создания профиля: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task SaveProfileAsync()
    {
        if (SelectedProfile is null) return;

        try
        {
            SelectedProfile.Name = string.IsNullOrWhiteSpace(ProfileName) ? "Без названия" : ProfileName.Trim();
            SelectedProfile.BaseUrl = BaseUrl.Trim();
            SelectedProfile.ApiKey = ApiKey.Trim();
            SelectedProfile.ModelName = string.IsNullOrWhiteSpace(ModelName) ? null : ModelName.Trim();

            await _db.SaveProfileAsync(SelectedProfile);
            await _db.SetActiveProfileAsync(SelectedProfile.Id);

            var idx = Profiles.IndexOf(SelectedProfile);
            if (idx >= 0)
            {
                _isUpdatingProfileList = true;
                try
                {
                    var refreshed = new ConnectionProfile
                    {
                        Id = SelectedProfile.Id,
                        Name = SelectedProfile.Name,
                        BaseUrl = SelectedProfile.BaseUrl,
                        ApiKey = SelectedProfile.ApiKey,
                        ModelName = SelectedProfile.ModelName,
                        IsActive = true
                    };
                    Profiles[idx] = refreshed;
                    SelectedProfile = refreshed;
                }
                finally
                {
                    _isUpdatingProfileList = false;
                }
            }

            StatusMessage = "Профиль сохранён";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка сохранения: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task DeleteProfileAsync()
    {
        if (Profiles.Count <= 1)
        {
            StatusMessage = "Нельзя удалить последний профиль";
            return;
        }

        if (SelectedProfile is null) return;

        try
        {
            var toDelete = SelectedProfile;
            await _db.DeleteProfileAsync(toDelete.Id);
            Profiles.Remove(toDelete);
            SelectedProfile = Profiles[0];
            StatusMessage = "Профиль удалён";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Ошибка удаления: {ex.Message}";
        }
    }


    [RelayCommand]
    private async Task LoadModelsAsync()
    {
        if (IsBusy) return;

        if (string.IsNullOrWhiteSpace(BaseUrl))
        {
            StatusMessage = "Сначала укажите Base URL";
            return;
        }

        var previousModel = ModelName;
        IsBusy = true;
        StatusMessage = "Загрузка моделей...";

        try
        {
            var models = await _llm.GetModelsAsync(new ConnectionProfile
            {
                BaseUrl = BaseUrl.Trim(),
                ApiKey = ApiKey.Trim()
            });

            AvailableModels.Clear();
            foreach (var model in models)
            {
                AvailableModels.Add(model);
            }

            if (!string.IsNullOrWhiteSpace(previousModel) && AvailableModels.Contains(previousModel))
            {
                ModelName = previousModel;
            }
            else if (AvailableModels.Count > 0)
            {
                ModelName = AvailableModels[0];
            }

            StatusMessage = $"Загружено моделей: {AvailableModels.Count}";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }


    private ConnectionProfile BuildActiveProfile() => new()
    {
        Id = SelectedProfile?.Id ?? 1,
        Name = string.IsNullOrWhiteSpace(ProfileName) ? (SelectedProfile?.Name ?? "Основной") : ProfileName.Trim(),
        BaseUrl = BaseUrl.Trim(),
        ApiKey = ApiKey.Trim(),
        ModelName = string.IsNullOrWhiteSpace(ModelName) ? null : ModelName.Trim(),
        IsActive = true
    };

}
