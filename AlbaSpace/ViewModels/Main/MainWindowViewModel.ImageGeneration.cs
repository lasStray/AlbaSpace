using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AlbaSpace.Models;
using AlbaSpace.Services;
using CommunityToolkit.Mvvm.Input;

namespace AlbaSpace.ViewModels;

public partial class MainWindowViewModel
{
    [RelayCommand]
    private void OpenImageGenerationSettings()
    {
        IsImageGenerationSettingsOpen = true;
    }

    [RelayCommand]
    private void CloseImageGenerationSettings()
    {
        IsImageGenerationSettingsOpen = false;
    }

    [RelayCommand]
    private async Task SaveImageGenerationSettingsAsync()
    {
        try
        {
            await _db.SaveGenerationSettingsAsync(BuildGenerationSettings());
            IsImageGenerationSettingsOpen = false;
            StatusMessage = "Настройки генерации изображений сохранены";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Не удалось сохранить настройки генерации изображений: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task LoadImageGenerationModelsAsync()
    {
        try
        {
            if (ImageGenerationRawEndpoint)
            {
                ImageGenerationStatus = "Raw endpoint включён: список моделей недоступен, введите имя модели вручную.";
                return;
            }

            ImageGenerationStatus = "Загружаю модели…";
            var models = await _imageGenerationService.GetModelsAsync(
                ImageGenerationProvider,
                ImageGenerationBaseUrl,
                ImageGenerationApiKey,
                ImageGenerationRawEndpoint);
            ImageGenerationModelOptions.Clear();
            foreach (var model in models)
                ImageGenerationModelOptions.Add(model);
            if (!string.IsNullOrWhiteSpace(ImageGenerationModel) &&
                !ImageGenerationModelOptions.Contains(ImageGenerationModel, StringComparer.OrdinalIgnoreCase))
                ImageGenerationModelOptions.Insert(0, ImageGenerationModel);
            ImageGenerationStatus = models.Count == 0 ? "Провайдер не вернул список моделей; введите модель вручную." : $"Загружено моделей: {models.Count}";
        }
        catch (Exception ex)
        {
            ImageGenerationStatus = $"Не удалось загрузить модели: {ex.Message}";
            StatusMessage = ImageGenerationStatus;
        }
    }

    [RelayCommand]
    private void OpenImageGenerationDialog()
    {
        ImageGenerationPrompt = InputText.Trim();
        ImageGenerationStatus = string.Empty;
        IsImageGenerationDialogOpen = true;
    }

    [RelayCommand]
    private void CloseImageGenerationDialog()
    {
        IsImageGenerationDialogOpen = false;
    }

    [RelayCommand]
    private async Task GenerateImageAsync()
    {
        if (_currentChat is null)
        {
            ImageGenerationStatus = "Сначала откройте чат.";
            return;
        }
        if (!CanConfigureImageGeneration)
        {
            ImageGenerationStatus = "Включите мультимедиа в настройках генерации.";
            return;
        }
        if (string.IsNullOrWhiteSpace(ImageGenerationPrompt))
        {
            ImageGenerationStatus = "Введите описание изображения.";
            return;
        }

        if (IsExternalImageProvider)
        {
            OpenExternalImageGenerator();
            return;
        }

        var targetChat = _currentChat;
        SetImageGenerationBusy(true);
        ImageGenerationStatus = "Генерирую изображение…";
        try
        {
            var instruction = new InlineImageInstruction(
                string.Empty, ImageGenerationPrompt.Trim(), string.Empty, ImageGenerationNegativePrompt,
                ImageGenerationAspectRatio, ImageGenerationImageSize, ImageGenerationQuality, null, string.Empty, null,
                string.Empty, 0, 0);
            var savedPath = await _imageGenerationService.GenerateImageAsync(BuildGenerationSettings(), instruction);
            await AddImageToCurrentChatAsync(savedPath, targetChat);
            ImageGenerationStatus = "Изображение добавлено в чат.";
            IsImageGenerationDialogOpen = false;
            StatusMessage = "Изображение сгенерировано и добавлено в чат";
        }
        catch (Exception ex)
        {
            ImageGenerationStatus = $"Ошибка генерации: {ex.Message}";
            StatusMessage = ImageGenerationStatus;
        }
        finally
        {
            SetImageGenerationBusy(false);
        }
    }

    [RelayCommand]
    private void OpenExternalImageGenerator()
    {
        var address = ImageGenerationProvider switch
        {
            "Naistera" or "Naistera (веб)" => "https://naistera.org",
            "Perchance (веб)" => "https://perchance.org/ai-text-to-image-generator",
            _ => string.Empty
        };
        if (string.IsNullOrWhiteSpace(address))
        {
            ImageGenerationStatus = "Выберите внешний генератор.";
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
            ImageGenerationStatus = ImageGenerationProvider is "Naistera" or "Naistera (веб)"
                ? "Открыл Naistera. Для автоматической генерации настройте API-токен из бота Naistera."
                : "Открыл Perchance. Для передачи промпта из чата используйте кнопку «Скопировать промпт и открыть Perchance», затем скачайте результат и импортируйте его.";
        }
        catch (Exception ex)
        {
            ImageGenerationStatus = $"Не удалось открыть внешний генератор: {ex.Message}";
            StatusMessage = ImageGenerationStatus;
        }
    }

    public async Task ImportGeneratedImageAsync(string sourcePath)
    {
        if (_currentChat is null)
        {
            ImageGenerationStatus = "Сначала откройте чат.";
            return;
        }

        var targetChat = _currentChat;
        SetImageGenerationBusy(true);
        ImageGenerationStatus = "Добавляю изображение в чат…";
        try
        {
            var savedPath = _imageGenerationService.ImportImage(sourcePath);
            await AddImageToCurrentChatAsync(savedPath, targetChat);
            ImageGenerationStatus = $"Изображение «{Path.GetFileName(sourcePath)}» добавлено в чат.";
            StatusMessage = ImageGenerationStatus;
        }
        catch (Exception ex)
        {
            ImageGenerationStatus = $"Не удалось добавить изображение: {ex.Message}";
            StatusMessage = ImageGenerationStatus;
        }
        finally
        {
            SetImageGenerationBusy(false);
        }
    }

    private int _activeImageGenerationCount;
    private readonly HashSet<int> _inlineImageMessagesInProgress = new();
    private readonly object _inlineImageProcessingLock = new();

    private void SetImageGenerationBusy(bool busy)
    {
        var activeCount = busy
            ? Interlocked.Increment(ref _activeImageGenerationCount)
            : Math.Max(0, Interlocked.Decrement(ref _activeImageGenerationCount));
        if (!busy && activeCount == 0)
            Interlocked.Exchange(ref _activeImageGenerationCount, 0);
        IsImageGenerating = activeCount > 0;
    }

    private void QueueInlineImageProcessing(Message message)
    {
        if (!EnableInlineImageGeneration || !IsMediaSendingEnabled || message.IsUser || message.Id <= 0)
            return;

        lock (_inlineImageProcessingLock)
        {
            if (!_inlineImageMessagesInProgress.Add(message.Id))
                return;
        }

        _ = ProcessInlineImagesAsync(message, BuildGenerationSettings());
    }

    private async Task ProcessInlineImagesAsync(Message message, GenerationSettings settings)
    {
        SetImageGenerationBusy(true);
        try
        {
            var instructions = InlineImageInstructionParser.FindPending(message.Content);
            if (instructions.Count == 0)
                return;

            for (var index = 0; index < instructions.Count; index++)
            {
                var instruction = instructions[index];
                var source = "[IMG:ERROR]";
                string? failure = null;
                try
                {
                    var savedPath = await _imageGenerationService.GenerateImageAsync(settings, instruction);
                    source = new Uri(Path.GetFullPath(savedPath)).AbsoluteUri;
                }
                catch (Exception ex)
                {
                    failure = ex.Message;
                }

                var currentContent = message.Content;
                var tagIndex = currentContent.IndexOf(instruction.FullTag, StringComparison.Ordinal);
                if (tagIndex < 0)
                    continue;

                var replacement = InlineImageInstructionParser.ReplaceSource(instruction, source);
                message.Content = currentContent[..tagIndex] + replacement + currentContent[(tagIndex + instruction.FullTag.Length)..];
                await _db.UpdateMessageContentAsync(message.Id, message.Content);

                if (failure is not null)
                {
                    ImageGenerationStatus = $"Inline-изображение {index + 1}/{instructions.Count}: {failure}";
                    StatusMessage = ImageGenerationStatus;
                }
                else
                {
                    ImageGenerationStatus = $"Inline-изображение {index + 1}/{instructions.Count} готово.";
                }
            }
        }
        catch (Exception ex)
        {
            ImageGenerationStatus = $"Не удалось сохранить результат inline-генерации: {ex.Message}";
            StatusMessage = ImageGenerationStatus;
        }
        finally
        {
            SetImageGenerationBusy(false);
            lock (_inlineImageProcessingLock)
                _inlineImageMessagesInProgress.Remove(message.Id);
        }
    }

    private async Task AddImageToCurrentChatAsync(string imagePath, Chat? targetChat)
    {
        var chat = targetChat ?? throw new InvalidOperationException("Активный чат был закрыт.");
        if (_currentChat?.Id != chat.Id)
            throw new InvalidOperationException("Активный чат изменился во время работы. Изображение не добавлено в другой чат.");
        var imageUri = new Uri(Path.GetFullPath(imagePath)).AbsoluteUri;
        var message = new Message
        {
            ChatId = chat.Id,
            Role = MessageRole.Assistant,
            Content = $"![Сгенерированное изображение]({imageUri})",
            SequenceNumber = (Messages.LastOrDefault()?.SequenceNumber ?? 0) + 1,
            CreatedAt = DateTime.UtcNow,
            IsSwipeTarget = true
        };

        await _db.AddMessageAsync(message);
        Messages.Add(message);
        UpdateSelectedChatMessageSummary();
        UpdateContextStats();
        var updatedAt = await _db.TouchChatAsync(chat.Id);
        MoveCurrentChatToTop(updatedAt);
    }
}
