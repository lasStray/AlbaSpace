using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using AlbaSpace.Models;
using AlbaSpace.Models.Settings;
using AlbaSpace.Services;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views.Chat;

public partial class ChatWorkspaceView : UserControl
{
    private const double BrowserMinWidth = 560;
    private const double BrowserMinHeight = 420;

    private readonly string _browserSettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlbaSpace", "internal-browser-settings.json");
    private readonly string _browserProfilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlbaSpace", "BrowserProfile");
    private readonly InternalBrowserSettings _browserSettings = new();
    private INotifyCollectionChanged? _subscribedMessages;
    private MainWindowViewModel? _subscribedVm;
    private Point _browserPointerStart;
    private double _browserStartX;
    private double _browserStartY;
    private double _browserStartWidth;
    private double _browserStartHeight;
    private bool _browserInitialized;
    private bool _browserSettingsLoaded;
    private bool _isDraggingBrowser;
    private bool _isResizingBrowser;

    public ChatWorkspaceView()
    {
        InitializeComponent();
        InternalBrowserWebView.EnvironmentRequested += InternalBrowserWebView_EnvironmentRequested;
        InternalBrowserWebView.NavigationCompleted += InternalBrowserWebView_NavigationCompleted;
        BrowserWindowBorder.PointerMoved += BrowserWindow_PointerMoved;
        BrowserWindowBorder.PointerReleased += BrowserWindow_PointerReleased;
        BrowserWindowBorder.PointerCaptureLost += BrowserWindow_PointerCaptureLost;

        // Enter отправляет сообщение, Shift+Enter переносит строку
        ChatInputBox.AddHandler(KeyDownEvent, ChatInputBox_KeyDown, RoutingStrategies.Tunnel);

        // Drag & Drop файлов в область ввода
        InputDropBorder.AddHandler(DragDrop.DragOverEvent, InputDropBorder_DragOver);
        InputDropBorder.AddHandler(DragDrop.DropEvent, InputDropBorder_Drop);

        DataContextChanged += (_, _) => AttachAutoScroll();
    }

    private void OpenInternalBrowser_Click(object? sender, RoutedEventArgs e)
    {
        InternalBrowserOverlay.IsVisible = true;
        if (!_browserSettingsLoaded)
            LoadBrowserSettings();

        Dispatcher.UIThread.Post(ApplyBrowserBounds, DispatcherPriority.Background);
        if (_browserInitialized)
            return;

        _browserInitialized = true;
        NavigateInternalBrowser(string.IsNullOrWhiteSpace(_browserSettings.LastUrl)
            ? "https://chub.ai/characters"
            : _browserSettings.LastUrl);
    }

    private void CloseInternalBrowser_Click(object? sender, RoutedEventArgs e)
    {
        SaveBrowserSettings();
        InternalBrowserOverlay.IsVisible = false;
    }

    private void BrowserSite_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string address })
            NavigateInternalBrowser(address);
    }

    private void BrowserSaveSite_Click(object? sender, RoutedEventArgs e)
    {
        if (!TryGetHttpsUri(BrowserAddressBox.Text ?? string.Empty, out var uri))
        {
            BrowserStatusText.Text = "Сохранить можно только корректный HTTPS-адрес.";
            return;
        }

        if (_browserSettings.Sites.Any(site => string.Equals(site.Url, uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase)))
        {
            BrowserStatusText.Text = "Этот сайт уже сохранён.";
            return;
        }

        _browserSettings.Sites.Add(new InternalBrowserSite { Name = uri.Host, Url = uri.AbsoluteUri });
        RenderBrowserSites();
        SaveBrowserSettings();
        BrowserStatusText.Text = $"Сайт {uri.Host} добавлен в закладки. Правый клик по закладке удаляет её.";
    }

    private void BrowserSavedSiteRemove_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: InternalBrowserSite site })
        {
            _browserSettings.Sites.Remove(site);
            RenderBrowserSites();
            SaveBrowserSettings();
        }
    }

    private void BrowserGo_Click(object? sender, RoutedEventArgs e) =>
        NavigateInternalBrowser(BrowserAddressBox.Text ?? string.Empty);

    private void BrowserAddress_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;

        e.Handled = true;
        NavigateInternalBrowser(BrowserAddressBox.Text ?? string.Empty);
    }

    private void BrowserBack_Click(object? sender, RoutedEventArgs e)
    {
        InternalBrowserWebView.GoBack();
        UpdateBrowserNavigationButtons();
    }

    private void BrowserForward_Click(object? sender, RoutedEventArgs e)
    {
        InternalBrowserWebView.GoForward();
        UpdateBrowserNavigationButtons();
    }

    private void BrowserRefresh_Click(object? sender, RoutedEventArgs e) =>
        InternalBrowserWebView.Refresh();

    private void NavigateInternalBrowser(string address)
    {
        if (!TryGetHttpsUri(address, out var uri))
        {
            BrowserStatusText.Text = "Разрешены только корректные HTTPS-адреса.";
            return;
        }

        BrowserAddressBox.Text = uri.AbsoluteUri;
        BrowserStatusText.Text = $"Загрузка {uri.Host}…";
        try
        {
            InternalBrowserWebView.Source = uri;
        }
        catch (Exception ex)
        {
            BrowserStatusText.Text = $"Не удалось открыть страницу: {ex.Message}";
        }
    }

    private static bool TryGetHttpsUri(string address, out Uri uri)
    {
        var candidate = address.Trim();
        if (!candidate.Contains("://", StringComparison.Ordinal))
            candidate = "https://" + candidate;

        return Uri.TryCreate(candidate, UriKind.Absolute, out uri!) && uri.Scheme == Uri.UriSchemeHttps;
    }

    private void InternalBrowserWebView_EnvironmentRequested(object? sender, WebViewEnvironmentRequestedEventArgs e)
    {
        if (e is not WindowsWebView2EnvironmentRequestedEventArgs windowsArgs)
            return;

        try
        {
            Directory.CreateDirectory(_browserProfilePath);
            windowsArgs.ProfileName = "AlbaSpace";
            windowsArgs.UserDataFolder = _browserProfilePath;
            windowsArgs.IsInPrivateModeEnabled = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            BrowserStatusText.Text = $"Не удалось подготовить профиль браузера: {ex.Message}";
        }
    }

    private void LoadBrowserSettings()
    {
        _browserSettingsLoaded = true;
        try
        {
            if (File.Exists(_browserSettingsPath))
            {
                var saved = JsonSerializer.Deserialize<InternalBrowserSettings>(File.ReadAllText(_browserSettingsPath));
                if (saved is not null)
                {
                    _browserSettings.Sites = saved.Sites
                        .Where(site => !string.IsNullOrWhiteSpace(site.Name) && TryGetHttpsUri(site.Url, out _))
                        .ToList();
                    _browserSettings.WindowX = Math.Max(0, saved.WindowX);
                    _browserSettings.WindowY = Math.Max(0, saved.WindowY);
                    _browserSettings.WindowWidth = Math.Clamp(saved.WindowWidth, BrowserMinWidth, 2400);
                    _browserSettings.WindowHeight = Math.Clamp(saved.WindowHeight, BrowserMinHeight, 1800);
                    _browserSettings.LastUrl = TryGetHttpsUri(saved.LastUrl, out var lastUri)
                        ? lastUri.AbsoluteUri
                        : string.Empty;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            BrowserStatusText.Text = $"Не удалось загрузить настройки браузера: {ex.Message}";
        }

        RenderBrowserSites();
    }

    private void SaveBrowserSettings()
    {
        try
        {
            var folder = Path.GetDirectoryName(_browserSettingsPath)
                ?? throw new InvalidOperationException("Не удалось определить папку настроек браузера.");
            Directory.CreateDirectory(folder);
            var tempPath = _browserSettingsPath + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(_browserSettings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tempPath, _browserSettingsPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            BrowserStatusText.Text = $"Не удалось сохранить настройки браузера: {ex.Message}";
        }
    }

    private void RenderBrowserSites()
    {
        BrowserCustomSitesPanel.Children.Clear();
        foreach (var site in _browserSettings.Sites)
        {
            var button = new Button
            {
                Classes = { "navTab" },
                Content = site.Name,
                Tag = site.Url,
                Margin = new Thickness(0, 0, 6, 0)
            };
            ToolTip.SetTip(button, "Открыть сайт; правый клик — удалить закладку");
            button.Click += BrowserSite_Click;
            var removeItem = new MenuItem { Header = "Удалить закладку", Tag = site };
            removeItem.Click += BrowserSavedSiteRemove_Click;
            button.ContextMenu = new ContextMenu { Items = { removeItem } };
            BrowserCustomSitesPanel.Children.Add(button);
        }
    }

    private void ApplyBrowserBounds()
    {
        var availableWidth = InternalBrowserOverlay.Bounds.Width;
        var availableHeight = InternalBrowserOverlay.Bounds.Height;
        if (availableWidth <= 0 || availableHeight <= 0)
            return;

        BrowserWindowBorder.Width = Math.Min(_browserSettings.WindowWidth, availableWidth);
        BrowserWindowBorder.Height = Math.Min(_browserSettings.WindowHeight, availableHeight);
        BrowserWindowBorder.Margin = new Thickness(
            Math.Clamp(_browserSettings.WindowX, 0, Math.Max(0, availableWidth - BrowserWindowBorder.Width)),
            Math.Clamp(_browserSettings.WindowY, 0, Math.Max(0, availableHeight - BrowserWindowBorder.Height)), 0, 0);
    }

    private void BrowserHeader_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        _isDraggingBrowser = true;
        _browserPointerStart = e.GetPosition(InternalBrowserOverlay);
        _browserStartX = BrowserWindowBorder.Margin.Left;
        _browserStartY = BrowserWindowBorder.Margin.Top;
        e.Pointer.Capture(BrowserWindowBorder);
        e.Handled = true;
    }

    private void BrowserResizeGrip_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        _isResizingBrowser = true;
        _browserPointerStart = e.GetPosition(InternalBrowserOverlay);
        _browserStartWidth = BrowserWindowBorder.Bounds.Width;
        _browserStartHeight = BrowserWindowBorder.Bounds.Height;
        e.Pointer.Capture(BrowserWindowBorder);
        e.Handled = true;
    }

    private void BrowserWindow_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDraggingBrowser && !_isResizingBrowser)
            return;

        var pointer = e.GetPosition(InternalBrowserOverlay);
        var deltaX = pointer.X - _browserPointerStart.X;
        var deltaY = pointer.Y - _browserPointerStart.Y;
        var availableWidth = InternalBrowserOverlay.Bounds.Width;
        var availableHeight = InternalBrowserOverlay.Bounds.Height;
        if (_isDraggingBrowser)
        {
            var x = Math.Clamp(_browserStartX + deltaX, 0, Math.Max(0, availableWidth - BrowserWindowBorder.Bounds.Width));
            var y = Math.Clamp(_browserStartY + deltaY, 0, Math.Max(0, availableHeight - BrowserWindowBorder.Bounds.Height));
            BrowserWindowBorder.Margin = new Thickness(x, y, 0, 0);
        }
        else
        {
            var minWidth = Math.Min(BrowserMinWidth, availableWidth);
            var minHeight = Math.Min(BrowserMinHeight, availableHeight);
            var maxWidth = Math.Max(minWidth, availableWidth - BrowserWindowBorder.Margin.Left);
            var maxHeight = Math.Max(minHeight, availableHeight - BrowserWindowBorder.Margin.Top);
            BrowserWindowBorder.Width = Math.Clamp(_browserStartWidth + deltaX, minWidth, maxWidth);
            BrowserWindowBorder.Height = Math.Clamp(_browserStartHeight + deltaY, minHeight, maxHeight);
        }
    }

    private void BrowserWindow_PointerReleased(object? sender, PointerReleasedEventArgs e) =>
        FinishBrowserPointerInteraction(e.Pointer);

    private void BrowserWindow_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) =>
        FinishBrowserPointerInteraction(null);

    private void FinishBrowserPointerInteraction(IPointer? pointer)
    {
        if (!_isDraggingBrowser && !_isResizingBrowser)
            return;

        _browserSettings.WindowX = BrowserWindowBorder.Margin.Left;
        _browserSettings.WindowY = BrowserWindowBorder.Margin.Top;
        _browserSettings.WindowWidth = BrowserWindowBorder.Bounds.Width;
        _browserSettings.WindowHeight = BrowserWindowBorder.Bounds.Height;
        _isDraggingBrowser = false;
        _isResizingBrowser = false;
        pointer?.Capture(null);
        SaveBrowserSettings();
    }

    private void InternalBrowserWebView_NavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (InternalBrowserWebView.Source is { } source)
        {
            BrowserAddressBox.Text = source.AbsoluteUri;
            if (e.IsSuccess && TryGetHttpsUri(source.AbsoluteUri, out var uri))
            {
                _browserSettings.LastUrl = uri.AbsoluteUri;
                SaveBrowserSettings();
            }
        }
        BrowserStatusText.Text = e.IsSuccess
            ? "Страница загружена. Внешние сайты могут ограничивать работу во встроенном просмотрщике."
            : "Не удалось загрузить страницу. Проверьте подключение или откройте сайт в обычном браузере.";
        UpdateBrowserNavigationButtons();
    }

    private void UpdateBrowserNavigationButtons()
    {
        BrowserBackButton.IsEnabled = InternalBrowserWebView.CanGoBack;
        BrowserForwardButton.IsEnabled = InternalBrowserWebView.CanGoForward;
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
