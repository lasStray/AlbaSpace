using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AlbaSpace.Models;
using AlbaSpace.Services;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Chat;

public partial class ChatWorkspaceView : UserControl
{
    private INotifyCollectionChanged? _subscribedMessages;
    private MainWindowViewModel? _subscribedVm;

    public ChatWorkspaceView()
    {
        InitializeComponent();

        // Enter отправляет сообщение, Shift+Enter переносит строку
        ChatInputBox.AddHandler(KeyDownEvent, ChatInputBox_KeyDown, RoutingStrategies.Tunnel);

        // Drag & Drop файлов в область ввода
        InputDropBorder.AddHandler(DragDrop.DragOverEvent, InputDropBorder_DragOver);
        InputDropBorder.AddHandler(DragDrop.DropEvent, InputDropBorder_Drop);

        DataContextChanged += (_, _) => AttachAutoScroll();
    }

    private void AttachAutoScroll()
    {
        if (_subscribedMessages is not null)
            _subscribedMessages.CollectionChanged -= Messages_CollectionChanged;

        if (_subscribedVm is not null)
            _subscribedVm.PropertyChanged -= ViewModel_PropertyChanged;

        if (DataContext is MainWindowViewModel vm)
        {
            _subscribedVm = vm;
            _subscribedVm.PropertyChanged += ViewModel_PropertyChanged;
            _subscribedMessages = vm.Messages;
            _subscribedMessages.CollectionChanged += Messages_CollectionChanged;
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.IsTyping) && _subscribedVm?.IsTyping == true)
            Dispatcher.UIThread.Post(() => ChatScrollViewer.ScrollToEnd(), DispatcherPriority.Background);
    }

    private void Messages_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        Dispatcher.UIThread.Post(() => ChatScrollViewer.ScrollToEnd(), DispatcherPriority.Background);

    private void ChatInputBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            e.Handled = true;
            if (DataContext is MainWindowViewModel vm && vm.SendMessageCommand.CanExecute(null))
                vm.SendMessageCommand.Execute(null);
        }
    }

    private void InputDropBorder_DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = DataContext is MainWindowViewModel vm &&
                        vm.IsMediaSendingEnabled &&
                        e.DataTransfer.TryGetFile() is not null
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private void InputDropBorder_Drop(object? sender, DragEventArgs e)
    {
        var file = e.DataTransfer.TryGetFile();
        if (file is not null && DataContext is MainWindowViewModel vm)
            vm.NotifyFileDropped(file.Name);
    }

    private async void ImportGeneratedImage_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        var path = await StoragePickerHelper.PickImageAsync(this, "Выберите изображение для чата");
        if (path is not null)
            await vm.ImportGeneratedImageAsync(path);
    }

    private async void GenerateWithPerchance_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm || string.IsNullOrWhiteSpace(vm.ImageGenerationPrompt))
        {
            if (DataContext is MainWindowViewModel currentVm)
                currentVm.ImageGenerationStatus = "Сначала введите промпт для изображения.";
            return;
        }

        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard
                ?? throw new InvalidOperationException("Буфер обмена недоступен.");
            await clipboard.SetTextAsync(vm.ImageGenerationPrompt.Trim());
            Process.Start(new ProcessStartInfo("https://perchance.org/ai-text-to-image-generator") { UseShellExecute = true });
            vm.ImageGenerationStatus = "Промпт скопирован. В Perchance вставьте его, создайте и скачайте изображение, затем вернитесь и нажмите «Импортировать изображение».";
        }
        catch (Exception ex)
        {
            vm.ImageGenerationStatus = $"Не удалось подготовить Perchance: {ex.Message}";
        }
    }

    private void ChatAvatar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (sender is not Control { DataContext: Message message } ||
            DataContext is not MainWindowViewModel vm)
        {
            return;
        }

        var bitmap = message.IsUser ? vm.UserAvatarBitmap : vm.CharacterAvatarBitmap;
        if (bitmap is null) return;

        vm.ToggleChatAvatarPreview(bitmap);
        e.Handled = true;
    }

    private async void CopyMessage_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is Message msg &&
            TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(msg.Content);
        }
    }

    private void SelectRecentChat_Click(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is global::AlbaSpace.Models.Chat selected &&
            DataContext is MainWindowViewModel vm)
        {
            RecentChatsButton.Flyout?.Hide();
            _ = vm.OpenChatFromSidebarCommand.ExecuteAsync(selected);
        }
    }

    private async void SaveChatFile_Click(object? sender, RoutedEventArgs e)
    {
        ShareChatButton.Flyout?.Hide();
        if (DataContext is not MainWindowViewModel vm || vm.SelectedChat is null)
            return;

        var suggestedName = ChatExportService.BuildSuggestedJsonFileName(vm.SelectedChat);
        var path = await StoragePickerHelper.SaveChatJsonAsync(this, suggestedName);
        if (path is null)
            return;

        try
        {
            var json = ChatExportService.ExportChatToJson(
                vm.SelectedChat,
                vm.Messages.ToList(),
                vm.ActivePersonaName);

            File.WriteAllText(path, json, ChatExportService.Utf8NoBom);
            vm.ShowToastCommand.Execute($"Копия файла чата сохранена: {Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            vm.ShowToastCommand.Execute($"Ошибка сохранения чата: {ex.Message}");
        }
    }

    private async void CopyChatJson_Click(object? sender, RoutedEventArgs e)
    {
        ShareChatButton.Flyout?.Hide();
        if (DataContext is not MainWindowViewModel vm || vm.SelectedChat is null)
            return;

        try
        {
            var json = ChatExportService.ExportChatToJson(
                vm.SelectedChat,
                vm.Messages.ToList(),
                vm.ActivePersonaName);

            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(json);
                vm.ShowToastCommand.Execute("Копия файла чата (JSON) скопирована в буфер");
            }
        }
        catch (Exception ex)
        {
            vm.ShowToastCommand.Execute($"Ошибка копирования: {ex.Message}");
        }
    }

    private async void SaveScreenshot_Click(object? sender, RoutedEventArgs e)
    {
        ShareChatButton.Flyout?.Hide();
        if (DataContext is not MainWindowViewModel vm || vm.SelectedChat is null)
            return;

        var suggestedName = ChatExportService.BuildSuggestedScreenshotFileName(vm.SelectedChat);
        var path = await StoragePickerHelper.SaveScreenshotAsync(this, suggestedName);
        if (path is null)
            return;

        try
        {
            var success = ChatExportService.TryCaptureControlToPng(ChatScrollViewer, path);
            if (success)
                vm.ShowToastCommand.Execute($"Скриншот содержимого чата сохранён: {Path.GetFileName(path)}");
            else
                vm.ShowToastCommand.Execute("Не удалось получить снимок содержимого чата.");
        }
        catch (Exception ex)
        {
            vm.ShowToastCommand.Execute($"Ошибка сохранения скриншота: {ex.Message}");
        }
    }

    private async void CopyChatText_Click(object? sender, RoutedEventArgs e)
    {
        ShareChatButton.Flyout?.Hide();
        if (DataContext is not MainWindowViewModel vm || vm.SelectedChat is null)
            return;

        try
        {
            var text = ChatExportService.ExportChatToPlainText(
                vm.SelectedChat,
                vm.Messages.ToList(),
                vm.ActivePersonaName);

            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(text);
                vm.ShowToastCommand.Execute("Текст диалога скопирован в буфер");
            }
        }
        catch (Exception ex)
        {
            vm.ShowToastCommand.Execute($"Ошибка копирования текста: {ex.Message}");
        }
    }
}
