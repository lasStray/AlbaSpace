using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using AlbaSpace.Services;
using AlbaSpace.ViewModels;
using AlbaSpace.Views.Helpers;

namespace AlbaSpace.Views;

public partial class MainWindow : Window
{
    private const string LayoutKey = "main_window";

    private double _lastNormalWidth = 1440;
    private double _lastNormalHeight = 900;
    private double _lastNormalX;
    private double _lastNormalY;
    private bool _hasNormalPosition;
    private SavedWindowLayout? _pendingRestore;

    public MainWindow()
    {
        InitializeComponent();
        RestoreWindowLayout();

        // Глобальные горячие клавиши: Ctrl+K (палитра команд), Ctrl+\ (Zen), Esc (закрыть модалки)
        AddHandler(KeyDownEvent, Window_KeyDown, RoutingStrategies.Tunnel);

        Opened += MainWindow_Opened;
        SizeChanged += MainWindow_SizeChanged;
        PositionChanged += MainWindow_PositionChanged;
        Closing += MainWindow_Closing;
    }

    private void RestoreWindowLayout()
    {
        if (WindowLayoutStore.TryGet(LayoutKey) is not { } saved)
            return;

        _pendingRestore = saved;
        _lastNormalWidth = Math.Max(MinWidth, saved.Width);
        _lastNormalHeight = Math.Max(MinHeight, saved.Height);
        _lastNormalX = saved.OffsetX;
        _lastNormalY = saved.OffsetY;
        _hasNormalPosition = saved.HasPosition;

        Width = _lastNormalWidth;
        Height = _lastNormalHeight;
        WindowState = saved.IsMaximized ? WindowState.Maximized : WindowState.Normal;
    }

    private void MainWindow_Opened(object? sender, EventArgs e)
    {
        if (_pendingRestore is not { } saved || saved.IsMaximized || !saved.HasPosition)
            return;

        var candidate = new PixelPoint((int)Math.Round(saved.OffsetX), (int)Math.Round(saved.OffsetY));
        var probe = new PixelPoint(candidate.X + 80, candidate.Y + 40);
        if (Screens?.All.Any(screen => screen.WorkingArea.Contains(probe)) == true)
            Position = candidate;
    }

    private void MainWindow_SizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (WindowState == WindowState.Normal &&
            e.NewSize.Width >= MinWidth &&
            e.NewSize.Height >= MinHeight)
        {
            _lastNormalWidth = e.NewSize.Width;
            _lastNormalHeight = e.NewSize.Height;
        }
    }

    private void MainWindow_PositionChanged(object? sender, PixelPointEventArgs e)
    {
        if (WindowState == WindowState.Normal)
        {
            _lastNormalX = e.Point.X;
            _lastNormalY = e.Point.Y;
            _hasNormalPosition = true;
        }
    }

    private void MainWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        var isMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            if (ClientSize.Width >= MinWidth && ClientSize.Height >= MinHeight)
            {
                _lastNormalWidth = ClientSize.Width;
                _lastNormalHeight = ClientSize.Height;
            }
            _lastNormalX = Position.X;
            _lastNormalY = Position.Y;
            _hasNormalPosition = true;
        }

        WindowLayoutStore.Save(
            LayoutKey,
            new SavedWindowLayout(
                Math.Round(_lastNormalWidth, 1),
                Math.Round(_lastNormalHeight, 1),
                Math.Round(_lastNormalX, 1),
                Math.Round(_lastNormalY, 1),
                isMaximized,
                _hasNormalPosition));
    }

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;

        if (e.Key == Key.K && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            e.Handled = true;
            vm.IsCommandPaletteOpen = !vm.IsCommandPaletteOpen;
        }
        else if ((e.Key == Key.Oem5 || e.Key == Key.OemBackslash || e.Key == Key.OemPipe) &&
                 e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            e.Handled = true;
            if (vm.ToggleZenModeCommand.CanExecute(null))
                vm.ToggleZenModeCommand.Execute(null);
        }
        else if (e.Key == Key.Escape && OverlayNavigationHelper.CloseTopOverlay(vm))
        {
            e.Handled = true;
        }
    }
}
