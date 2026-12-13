using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using AlbaSpace.Services;
using PathShape = Avalonia.Controls.Shapes.Path;

namespace AlbaSpace.Views.Helpers;

/// <summary>
/// Подключает к любому модальному Border перетаскивание за шапку, изменение размера
/// за нижний правый уголок, сброс по двойному клику на шапку и сохранение геометрии между запусками.
/// </summary>
internal static class DraggableResizableModalHelper
{
    public static void Attach(
        string windowKey,
        Control host,
        Border modal,
        double defaultWidth,
        double defaultHeight,
        double minWidth,
        double minHeight,
        double headerDragHeight = 68,
        double defaultOffsetX = 0,
        double defaultOffsetY = 0,
        string? gripStrokeHex = null,
        string? gripHoverStrokeHex = null)
    {
        _ = new Controller(
            windowKey,
            host,
            modal,
            defaultWidth,
            defaultHeight,
            minWidth,
            minHeight,
            headerDragHeight,
            defaultOffsetX,
            defaultOffsetY,
            gripStrokeHex,
            gripHoverStrokeHex);
    }

    private sealed class Controller
    {
        private const double ViewportMargin = 16;

        private readonly string _windowKey;
        private readonly Control _host;
        private readonly Border _modal;
        private readonly double _defaultWidth;
        private readonly double _defaultHeight;
        private readonly double _minWidth;
        private readonly double _minHeight;
        private readonly double _headerDragHeight;
        private readonly double _defaultOffsetX;
        private readonly double _defaultOffsetY;
        private readonly IBrush? _customNormalBrush;
        private readonly IBrush? _customHoverBrush;

        private readonly TranslateTransform _translate = new();
        private readonly Border _resizeGrip;
        private readonly PathShape _gripPath;

        private bool _isDragging;
        private Point _dragStartPoint;
        private double _dragStartX;
        private double _dragStartY;

        private bool _isResizing;
        private Point _resizeStartPoint;
        private double _resizeStartWidth;
        private double _resizeStartHeight;
        private double _resizeStartX;
        private double _resizeStartY;

        public Controller(
            string windowKey,
            Control host,
            Border modal,
            double defaultWidth,
            double defaultHeight,
            double minWidth,
            double minHeight,
            double headerDragHeight,
            double defaultOffsetX,
            double defaultOffsetY,
            string? gripStrokeHex,
            string? gripHoverStrokeHex)
        {
            _windowKey = windowKey;
            _host = host;
            _modal = modal;
            _defaultWidth = defaultWidth;
            _defaultHeight = defaultHeight;
            _minWidth = minWidth;
            _minHeight = minHeight;
            _headerDragHeight = headerDragHeight;
            _defaultOffsetX = defaultOffsetX;
            _defaultOffsetY = defaultOffsetY;

            _customNormalBrush = TryParseBrush(gripStrokeHex);
            _customHoverBrush = TryParseBrush(gripHoverStrokeHex);

            _modal.MinWidth = _minWidth;
            _modal.MinHeight = _minHeight;
            _modal.MaxWidth = double.PositiveInfinity;
            _modal.MaxHeight = double.PositiveInfinity;
            _modal.RenderTransform = _translate;

            (_resizeGrip, _gripPath) = InjectResizeGrip(_modal);

            RestoreLayout();
            SyncGripMargin();
            ApplyGripBrush(hovered: false);

            _modal.PointerPressed += OnModalPointerPressed;
            _modal.PointerMoved += OnModalPointerMoved;
            _modal.PointerReleased += OnModalPointerReleased;
            _modal.PointerCaptureLost += OnModalPointerCaptureLost;
            _modal.AttachedToVisualTree += OnModalAttached;
            _modal.PropertyChanged += OnModalPropertyChanged;
            _modal.ActualThemeVariantChanged += (_, _) => ApplyGripBrush(hovered: false);

            _resizeGrip.PointerPressed += OnResizePointerPressed;
            _resizeGrip.PointerMoved += OnResizePointerMoved;
            _resizeGrip.PointerReleased += OnResizePointerReleased;
            _resizeGrip.PointerCaptureLost += OnResizePointerCaptureLost;
            _resizeGrip.PointerEntered += (_, _) => ApplyGripBrush(hovered: true);
            _resizeGrip.PointerExited += (_, _) => ApplyGripBrush(hovered: false);

            _host.SizeChanged += (_, _) => ClampToViewport();
            _host.PropertyChanged += OnHostPropertyChanged;
        }

        private static (Border Grip, PathShape Path) InjectResizeGrip(Border modal)
        {
            var originalChild = modal.Child;
            modal.Child = null;

            var wrapper = new Grid();
            if (originalChild is not null)
                wrapper.Children.Add(originalChild);

            var gripPath = new PathShape
            {
                StrokeThickness = 1.5,
                StrokeLineCap = PenLineCap.Round,
                Data = Geometry.Parse("M 11 2 L 2 11 M 11 6.5 L 6.5 11")
            };

            var canvas = new Canvas
            {
                Width = 12,
                Height = 12,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 5, 5),
                IsHitTestVisible = false
            };
            canvas.Children.Add(gripPath);

            var grip = new Border
            {
                Width = 22,
                Height = 22,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.BottomRightCorner),
                ZIndex = 200,
                Child = canvas
            };
            ToolTip.SetTip(grip, "Потяните за уголок, чтобы изменить размер (двойной клик по шапке — сброс)");

            wrapper.Children.Add(grip);
            modal.Child = wrapper;

            return (grip, gripPath);
        }

        private void SyncGripMargin()
        {
            var p = _modal.Padding;
            _resizeGrip.Margin = new Thickness(0, 0, -p.Right, -p.Bottom);
        }

        private void ApplyGripBrush(bool hovered)
        {
            if (hovered)
            {
                _gripPath.Stroke = _customHoverBrush
                    ?? ResolveThemeBrush("Theme.AccentBrush")
                    ?? new SolidColorBrush(Color.Parse("#9EDDE7"));
                _gripPath.Opacity = 1.0;
            }
            else
            {
                _gripPath.Stroke = _customNormalBrush
                    ?? ResolveThemeBrush("Theme.MutedForegroundBrush")
                    ?? new SolidColorBrush(Color.Parse("#6F8094"));
                _gripPath.Opacity = _customNormalBrush is not null ? 1.0 : 0.7;
            }
        }

        private void RestoreLayout()
        {
            if (WindowLayoutStore.TryGet(_windowKey) is { } saved)
            {
                _modal.Width = Math.Max(_minWidth, saved.Width);
                _modal.Height = Math.Max(_minHeight, saved.Height);
                _translate.X = saved.OffsetX;
                _translate.Y = saved.OffsetY;
            }
            else
            {
                _modal.Width = _defaultWidth;
                _modal.Height = _defaultHeight;
                _translate.X = _defaultOffsetX;
                _translate.Y = _defaultOffsetY;
            }
        }

        private void SaveCurrentLayout()
        {
            var width = GetCurrentWidth();
            var height = GetCurrentHeight();
            if (width <= 0 || height <= 0)
                return;

            WindowLayoutStore.Save(
                _windowKey,
                new SavedWindowLayout(
                    Math.Round(width, 1),
                    Math.Round(height, 1),
                    Math.Round(_translate.X, 1),
                    Math.Round(_translate.Y, 1)));
        }

        private void ResetLayout()
        {
            _modal.Width = _defaultWidth;
            _modal.Height = _defaultHeight;
            _translate.X = _defaultOffsetX;
            _translate.Y = _defaultOffsetY;
            WindowLayoutStore.Remove(_windowKey);
            ClampToViewport();
        }

        private void OnModalAttached(object? sender, VisualTreeAttachmentEventArgs e)
        {
            SyncGripMargin();
            ApplyGripBrush(hovered: false);
            ClampToViewport();
        }

        private void OnModalPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == Border.PaddingProperty)
                SyncGripMargin();
            else if (e.Property == Visual.IsVisibleProperty && e.GetNewValue<bool>())
                ClampToViewport();
        }

        private void OnHostPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == Visual.IsVisibleProperty && e.GetNewValue<bool>())
                ClampToViewport();
        }

        private void OnModalPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (e.Handled || !e.GetCurrentPoint(_host).Properties.IsLeftButtonPressed)
                return;

            var localPos = e.GetPosition(_modal);
            if (localPos.Y > _headerDragHeight)
                return;

            if (IsInteractiveSource(e.Source as Visual))
                return;

            if (e.ClickCount == 2)
            {
                ResetLayout();
                e.Handled = true;
                return;
            }

            _isDragging = true;
            _dragStartPoint = e.GetPosition(_host);
            _dragStartX = _translate.X;
            _dragStartY = _translate.Y;
            e.Pointer.Capture(_modal);
            e.Handled = true;
        }

        private void OnModalPointerMoved(object? sender, PointerEventArgs e)
        {
            if (!_isDragging)
                return;

            var current = e.GetPosition(_host);
            var nextX = _dragStartX + (current.X - _dragStartPoint.X);
            var nextY = _dragStartY + (current.Y - _dragStartPoint.Y);
            ApplyClampedTranslation(nextX, nextY);
            e.Handled = true;
        }

        private void OnModalPointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (!_isDragging)
                return;

            _isDragging = false;
            if (Equals(e.Pointer.Captured, _modal))
                e.Pointer.Capture(null);
            SaveCurrentLayout();
            e.Handled = true;
        }

        private void OnModalPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            if (_isDragging)
            {
                _isDragging = false;
                SaveCurrentLayout();
            }
        }

        private void OnResizePointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(_host).Properties.IsLeftButtonPressed)
                return;

            _isResizing = true;
            _resizeStartPoint = e.GetPosition(_host);
            _resizeStartWidth = GetCurrentWidth();
            _resizeStartHeight = GetCurrentHeight();
            _resizeStartX = _translate.X;
            _resizeStartY = _translate.Y;
            e.Pointer.Capture(_resizeGrip);
            e.Handled = true;
        }

        private void OnResizePointerMoved(object? sender, PointerEventArgs e)
        {
            if (!_isResizing)
                return;

            var current = e.GetPosition(_host);
            var dx = current.X - _resizeStartPoint.X;
            var dy = current.Y - _resizeStartPoint.Y;

            var viewportW = _host.Bounds.Width;
            var viewportH = _host.Bounds.Height;

            var startBaseLeft = GetBaseLeft(viewportW, _resizeStartWidth);
            var startBaseTop = GetBaseTop(viewportH, _resizeStartHeight);
            var startActualLeft = startBaseLeft + _resizeStartX;
            var startActualTop = startBaseTop + _resizeStartY;

            var maxWidth = viewportW > 0
                ? Math.Max(_minWidth, viewportW - startActualLeft - ViewportMargin)
                : 2400;
            var maxHeight = viewportH > 0
                ? Math.Max(_minHeight, viewportH - startActualTop - ViewportMargin)
                : 1800;

            var newWidth = Math.Clamp(_resizeStartWidth + dx, _minWidth, maxWidth);
            var newHeight = Math.Clamp(_resizeStartHeight + dy, _minHeight, maxHeight);

            var nextBaseLeft = GetBaseLeft(viewportW, newWidth);
            var nextBaseTop = GetBaseTop(viewportH, newHeight);

            _modal.Width = newWidth;
            _modal.Height = newHeight;

            // Сохраняем положение левого верхнего угла неизменным при любом выравнивании окна,
            // чтобы нижний правый уголок следовал за курсором 1:1.
            _translate.X = startActualLeft - nextBaseLeft;
            _translate.Y = startActualTop - nextBaseTop;
            e.Handled = true;
        }

        private void OnResizePointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (!_isResizing)
                return;

            _isResizing = false;
            if (Equals(e.Pointer.Captured, _resizeGrip))
                e.Pointer.Capture(null);
            SaveCurrentLayout();
            e.Handled = true;
        }

        private void OnResizePointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            if (_isResizing)
            {
                _isResizing = false;
                SaveCurrentLayout();
            }
        }

        private void ClampToViewport()
        {
            var viewportW = _host.Bounds.Width;
            var viewportH = _host.Bounds.Height;
            if (viewportW <= 0 || viewportH <= 0)
                return;

            var maxW = Math.Max(_minWidth, viewportW - ViewportMargin * 2);
            var maxH = Math.Max(_minHeight, viewportH - ViewportMargin * 2);

            if (GetCurrentWidth() > maxW)
                _modal.Width = maxW;
            if (GetCurrentHeight() > maxH)
                _modal.Height = maxH;

            ApplyClampedTranslation(_translate.X, _translate.Y);
        }

        private void ApplyClampedTranslation(double targetX, double targetY)
        {
            var viewportW = _host.Bounds.Width;
            var viewportH = _host.Bounds.Height;
            if (viewportW <= 0 || viewportH <= 0)
            {
                _translate.X = targetX;
                _translate.Y = targetY;
                return;
            }

            var winW = GetCurrentWidth();
            var winH = GetCurrentHeight();

            var baseLeft = GetBaseLeft(viewportW, winW);
            var baseTop = GetBaseTop(viewportH, winH);

            var minLeft = ViewportMargin;
            var maxLeft = Math.Max(minLeft, viewportW - winW - ViewportMargin);
            var clampedLeft = Math.Clamp(baseLeft + targetX, minLeft, maxLeft);

            var minTop = ViewportMargin;
            var maxTop = Math.Max(minTop, viewportH - winH - ViewportMargin);
            var clampedTop = Math.Clamp(baseTop + targetY, minTop, maxTop);

            _translate.X = clampedLeft - baseLeft;
            _translate.Y = clampedTop - baseTop;
        }

        private double GetCurrentWidth() =>
            double.IsNaN(_modal.Width) || _modal.Width <= 0
                ? (_modal.Bounds.Width > 0 ? _modal.Bounds.Width : _defaultWidth)
                : _modal.Width;

        private double GetCurrentHeight() =>
            double.IsNaN(_modal.Height) || _modal.Height <= 0
                ? (_modal.Bounds.Height > 0 ? _modal.Bounds.Height : _defaultHeight)
                : _modal.Height;

        private double GetBaseLeft(double viewportW, double winW)
        {
            var m = _modal.Margin;
            return _modal.HorizontalAlignment switch
            {
                HorizontalAlignment.Left => m.Left,
                HorizontalAlignment.Right => viewportW - m.Right - winW,
                _ => m.Left + (viewportW - m.Left - m.Right - winW) / 2.0
            };
        }

        private double GetBaseTop(double viewportH, double winH)
        {
            var m = _modal.Margin;
            return _modal.VerticalAlignment switch
            {
                VerticalAlignment.Top => m.Top,
                VerticalAlignment.Bottom => viewportH - m.Bottom - winH,
                _ => m.Top + (viewportH - m.Top - m.Bottom - winH) / 2.0
            };
        }

        private bool IsInteractiveSource(Visual? source)
        {
            var current = source;
            while (current is not null && !ReferenceEquals(current, _modal))
            {
                if (ReferenceEquals(current, _resizeGrip))
                    return true;

                if (current is Button or ToggleButton or TextBox or ComboBox or CheckBox or Slider
                    or RadioButton or ToggleSwitch or ScrollBar or Thumb or ListBoxItem or TabItem or NumericUpDown)
                {
                    return true;
                }

                current = current.GetVisualParent();
            }

            return false;
        }

        private static IBrush? TryParseBrush(string? hex) =>
            !string.IsNullOrWhiteSpace(hex) && Color.TryParse(hex, out var c)
                ? new SolidColorBrush(c)
                : null;

        private static IBrush? ResolveThemeBrush(string resourceKey) =>
            Application.Current?.TryGetResource(resourceKey, null, out var res) == true
                ? res as IBrush
                : null;
    }
}
