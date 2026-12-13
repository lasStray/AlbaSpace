using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using AlbaSpace.Services;

namespace AlbaSpace.Views.Overlays;

public partial class FloatingAvatarPreviewView : UserControl
{
    private const string LayoutKey = "floating_avatar_preview";
    private const double DefaultWidth = 260;
    private const double DefaultLeft = 78;
    private const double DefaultBottom = 24;

    private bool _avatarDragging;
    private bool _avatarResizing;
    private Point _avatarStart;
    private Thickness _avatarMargin;
    private double _avatarStartWidth;

    public FloatingAvatarPreviewView()
    {
        InitializeComponent();
        RestoreLayout();
    }

    private Visual RelativeHost => TopLevel.GetTopLevel(this) as Visual ?? this;

    private void RestoreLayout()
    {
        if (WindowLayoutStore.TryGet(LayoutKey) is not { } saved)
            return;

        ChatAvatarFloat.Width = Math.Clamp(saved.Width, 100, 1200);
        ChatAvatarFloat.Margin = new Thickness(
            Math.Max(0, saved.OffsetX), 0, 0, Math.Max(0, saved.OffsetY));
    }

    private void SaveLayout()
    {
        var width = double.IsNaN(ChatAvatarFloat.Width) ? DefaultWidth : ChatAvatarFloat.Width;
        var margin = ChatAvatarFloat.Margin;
        WindowLayoutStore.Save(
            LayoutKey,
            new SavedWindowLayout(
                Math.Round(width, 1),
                Math.Round(width, 1),
                Math.Round(margin.Left, 1),
                Math.Round(margin.Bottom, 1)));
    }

    private void ResetLayout()
    {
        ChatAvatarFloat.Width = DefaultWidth;
        ChatAvatarFloat.Margin = new Thickness(DefaultLeft, 0, 0, DefaultBottom);
        WindowLayoutStore.Remove(LayoutKey);
    }

    private void AvatarFloat_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
        {
            ResetLayout();
            e.Handled = true;
            return;
        }

        _avatarDragging = true;
        _avatarStart = e.GetPosition(RelativeHost);
        _avatarMargin = ChatAvatarFloat.Margin;
        e.Pointer.Capture(sender as IInputElement);
        e.Handled = true;
    }

    private void ChatAvatar_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_avatarDragging) return;
        var p = e.GetPosition(RelativeHost);
        ChatAvatarFloat.Margin = new Thickness(
            Math.Max(0, _avatarMargin.Left + p.X - _avatarStart.X), 0, 0,
            Math.Max(0, _avatarMargin.Bottom - (p.Y - _avatarStart.Y)));
    }

    private void ChatAvatar_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_avatarDragging) return;
        _avatarDragging = false;
        e.Pointer.Capture(null);
        SaveLayout();
    }

    private void ChatAvatarResize_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _avatarResizing = true;
        _avatarStart = e.GetPosition(RelativeHost);
        _avatarStartWidth = ChatAvatarFloat.Width;
        e.Pointer.Capture(sender as IInputElement);
        e.Handled = true;
    }

    private void ChatAvatarResize_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_avatarResizing) return;
        var width = Math.Clamp(_avatarStartWidth + (e.GetPosition(RelativeHost).X - _avatarStart.X), 100, 1200);
        ChatAvatarFloat.Width = width;
    }

    private void ChatAvatarResize_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_avatarResizing) return;
        _avatarResizing = false;
        e.Pointer.Capture(null);
        SaveLayout();
    }
}
