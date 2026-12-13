using System;
using System.ComponentModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AlbaSpace.ViewModels;

namespace AlbaSpace.Views.Overlays;

/// <summary>
/// Полноэкранный стартовый экран AlbaSpace (PlayStation-стиль):
/// открывается при запуске, поддерживает плавное интерактивное сползание вверх
/// (колесом мыши или перетягиванием с возможностью придержать на середине)
/// и кинематографический glide-переход в рабочее пространство.
/// </summary>
public partial class HomeScreenOverlayView : UserControl
{
    private const double ProgrammaticSlideDurationMs = 800.0;
    private MainWindowViewModel? _vm;

    private DispatcherTimer? _animTimer;
    private readonly Stopwatch _animStopwatch = new();
    private double _lastElapsedSeconds;
    private double _animFromY;
    private double _animToY;
    private double _currentY;
    private double _targetY;
    private bool _initialized;

    private bool _isDragging;
    private Point _dragStartPoint;
    private double _dragStartCurtainY;

    private enum AnimMode { None, Programmatic, Spring }
    private AnimMode _currentMode = AnimMode.None;

    private TranslateTransform? _curtainTransform;
    private TranslateTransform CurtainTransform => _curtainTransform ??= EnsureCurtainTransform();

    private TranslateTransform EnsureCurtainTransform()
    {
        var grid = this.FindControl<Grid>("HomeCurtainRoot") ?? HomeCurtainRoot;
        if (grid?.RenderTransform is TranslateTransform existing)
            return existing;

        var tt = new TranslateTransform(0, 0);
        if (grid is not null)
            grid.RenderTransform = tt;
        return tt;
    }

    public HomeScreenOverlayView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        AttachedToVisualTree += OnAttached;
        DetachedFromVisualTree += OnDetached;
    }

    private void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        BindViewModel(DataContext as MainWindowViewModel);
        if (!_initialized && _vm is not null)
        {
            _initialized = true;
            ApplyInstantState(_vm.IsStartPageActive);
        }
    }

    private void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        StopAnimationTimer();
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        BindViewModel(DataContext as MainWindowViewModel);
        if (_vm is not null && !_initialized)
        {
            _initialized = true;
            ApplyInstantState(_vm.IsStartPageActive);
        }
    }

    private void BindViewModel(MainWindowViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        if (_vm is not null)
            _vm.PropertyChanged -= OnViewModelPropertyChanged;

        _vm = vm;
        if (_vm is not null)
            _vm.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.IsStartPageActive) || _vm is null)
            return;

        AnimateCurtain(_vm.IsStartPageActive);
    }

    private double GetSlideDistance()
    {
        var h = Bounds.Height;
        if (h < 200 && TopLevel.GetTopLevel(this) is Window win && win.ClientSize.Height > 200)
            h = win.ClientSize.Height;
        return Math.Max(h, 1080);
    }

    private void ApplyInstantState(bool visible)
    {
        StopAnimationTimer();
        _isDragging = false;
        var distance = GetSlideDistance();
        _currentY = visible ? 0 : -distance;
        _targetY = _currentY;
        CurtainTransform.Y = _currentY;
        UpdateCurtainVisuals(_currentY, distance);
    }

    private void UpdateCurtainVisuals(double currentY, double distance)
    {
        var progress = Math.Clamp(-currentY / distance, 0.0, 1.0);

        // При удержании на середине (0% - 82%) шторка остаётся на 100% плотной и чёткой.
        // Мягкое растворение происходит только на последних 18% перед полным уходом.
        if (progress <= 0.82)
        {
            HomeCurtainRoot.Opacity = 1.0;
        }
        else
        {
            HomeCurtainRoot.Opacity = Math.Max(0.0, 1.0 - (progress - 0.82) / 0.18);
        }

        if (progress >= 0.999)
        {
            IsVisible = false;
            IsHitTestVisible = false;
        }
        else
        {
            IsVisible = true;
            IsHitTestVisible = true;
        }
    }

    private void AnimateCurtain(bool show)
    {
        var distance = GetSlideDistance();
        StopAnimationTimer();
        _isDragging = false;

        if (show)
        {
            if (!IsVisible)
            {
                _currentY = -distance;
                CurtainTransform.Y = _currentY;
                HomeCurtainRoot.Opacity = 0.95;
            }
            IsVisible = true;
            IsHitTestVisible = true;
            _animFromY = CurtainTransform.Y;
            _animToY = 0;
            _targetY = 0;
        }
        else
        {
            if (!IsVisible) return;
            _animFromY = CurtainTransform.Y;
            _animToY = -distance;
            _targetY = -distance;
        }

        _animStopwatch.Restart();
        _currentMode = AnimMode.Programmatic;
        EnsureAnimationTimer();
    }

    private void StartSpringAnimation()
    {
        _currentMode = AnimMode.Spring;
        _animStopwatch.Restart();
        _lastElapsedSeconds = 0;
        EnsureAnimationTimer();
    }

    private void EnsureAnimationTimer()
    {
        if (_animTimer is null)
        {
            _animTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(10)
            };
            _animTimer.Tick += OnAnimationTick;
            _animTimer.Start();
        }
    }

    private void StopAnimationTimer()
    {
        if (_animTimer is not null)
        {
            _animTimer.Stop();
            _animTimer.Tick -= OnAnimationTick;
            _animTimer = null;
        }
        _currentMode = AnimMode.None;
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        var distance = GetSlideDistance();

        if (_currentMode == AnimMode.Programmatic)
        {
            var elapsedMs = _animStopwatch.Elapsed.TotalMilliseconds;
            var t = Math.Clamp(elapsedMs / ProgrammaticSlideDurationMs, 0.0, 1.0);

            // Мягкая и плавная Quartic-кривая (QuarticEaseOut)
            var inv = 1.0 - t;
            var eased = 1.0 - inv * inv * inv * inv;
            _currentY = _animFromY + (_animToY - _animFromY) * eased;

            CurtainTransform.Y = _currentY;
            UpdateCurtainVisuals(_currentY, distance);

            if (t >= 1.0)
            {
                StopAnimationTimer();
                _currentY = _animToY;
                _targetY = _animToY;
                CurtainTransform.Y = _currentY;
                UpdateCurtainVisuals(_currentY, distance);
            }
        }
        else if (_currentMode == AnimMode.Spring)
        {
            var currentElapsedSeconds = _animStopwatch.Elapsed.TotalSeconds;
            var dt = currentElapsedSeconds - _lastElapsedSeconds;
            _lastElapsedSeconds = currentElapsedSeconds;

            dt = Math.Clamp(dt, 0.001, 0.05);

            // Плавное бархатистое экспоненциальное сглаживание (lambda = 5.5 для роскошного скольжения)
            var factor = 1.0 - Math.Exp(-dt * 5.5);
            _currentY += (_targetY - _currentY) * factor;

            if (Math.Abs(_currentY - _targetY) < 0.6)
            {
                _currentY = _targetY;
                StopAnimationTimer();

                // Если при прокрутке дошли до самого верха — переходим в рабочее окно
                if (_targetY <= -distance + 15 && _vm is not null && _vm.IsStartPageActive)
                {
                    _vm.EnterWorkspaceCommand.Execute(null);
                }
            }

            CurtainTransform.Y = _currentY;
            UpdateCurtainVisuals(_currentY, distance);
        }
    }

    // --- Интерактивная прокрутка колесом мыши с фиксацией в любой точке («придержать на середине») ---
    private void HomeCurtain_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_vm is null || !_vm.IsStartPageActive) return;

        e.Handled = true;
        var distance = GetSlideDistance();

        // Delta.Y < 0: прокрутка вниз — мягко приподнимает шторку, открывая рабочее окно
        // Delta.Y > 0: прокрутка вверх — опускает шторку обратно
        // Шаг 55px за щелчок обеспечивает полный контроль: можно плавно приподнять на 50% и остановиться!
        var step = 55.0 * Math.Clamp(Math.Abs(e.Delta.Y), 0.5, 2.0);

        if (e.Delta.Y < 0)
        {
            _targetY = Math.Clamp(_targetY - step, -distance, 0);
        }
        else if (e.Delta.Y > 0)
        {
            _targetY = Math.Clamp(_targetY + step, -distance, 0);
        }

        StartSpringAnimation();
    }

    // --- Интерактивное перетягивание шторки мышью / тачпадом ---
    private void HomeCurtain_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm is null || !_vm.IsStartPageActive) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        // Если нажали на кнопку или внутри кнопки — отдаём управление кнопке
        if (e.Source is Button || (e.Source is Visual v && v.FindAncestorOfType<Button>() is not null))
            return;

        StopAnimationTimer();
        _isDragging = true;
        _dragStartPoint = e.GetPosition(this);
        _dragStartCurtainY = CurtainTransform.Y;
        _currentY = _dragStartCurtainY;
        _targetY = _currentY;

        e.Pointer.Capture(HomeCurtainRoot);
        e.Handled = true;
    }

    private void HomeCurtain_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDragging) return;

        var currentPoint = e.GetPosition(this);
        var deltaY = currentPoint.Y - _dragStartPoint.Y;
        var distance = GetSlideDistance();

        // 1:1 прямое плавное следование за курсором
        _targetY = Math.Clamp(_dragStartCurtainY + deltaY, -distance, 0);
        _currentY = _targetY;

        CurtainTransform.Y = _currentY;
        UpdateCurtainVisuals(_currentY, distance);
        e.Handled = true;
    }

    private void HomeCurtain_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDragging) return;

        _isDragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;

        var distance = GetSlideDistance();

        // Если вытянули шторку до самого верха (> 92%) — завершаем переход в рабочее окно
        if (_currentY <= -distance * 0.92)
        {
            if (_vm is not null && _vm.EnterWorkspaceCommand.CanExecute(null))
                _vm.EnterWorkspaceCommand.Execute(null);
            else
                AnimateCurtain(false);
        }
        else
        {
            // Шторка остаётся ровно там, где её отпустил пользователь («придержать на середине»)
            _targetY = _currentY;
        }
    }

    private void HomeCurtain_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_isDragging)
        {
            _isDragging = false;
            _targetY = _currentY;
        }
    }

    private void HomeCurtain_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null || !_vm.IsStartPageActive) return;

        var distance = GetSlideDistance();
        if (e.Key is Key.Down or Key.PageDown)
        {
            e.Handled = true;
            _targetY = Math.Clamp(_targetY - 140.0, -distance, 0);
            StartSpringAnimation();
        }
        else if (e.Key is Key.Up or Key.PageUp)
        {
            e.Handled = true;
            _targetY = Math.Clamp(_targetY + 140.0, -distance, 0);
            StartSpringAnimation();
        }
    }

    private void ExitButton_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
            window.Close();
    }
}
