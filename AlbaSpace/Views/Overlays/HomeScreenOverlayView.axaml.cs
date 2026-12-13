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
/// VSync-синхронизированная физика скольжения/перетягивания без отключения живой верстки.
/// </summary>
public partial class HomeScreenOverlayView : UserControl
{
    private const double ProgrammaticSlideDurationMs = 520.0;
    private const double DefaultSpringOmega = 14.0;
    private const double GlideSpringOmega = 11.5;
    private const double TopAutoDismissRatio = 0.82;
    private const double DragAutoDismissRatio = 0.72;

    private MainWindowViewModel? _vm;

    private DispatcherTimer? _fallbackTimer;
    private int _frameGeneration;
    private bool _isLoopRunning;
    private bool _awaitingClockAnchor;
    private bool _hasLastFrameTime;
    private TimeSpan _animStartTime;
    private TimeSpan _lastFrameTime;

    private double _animFromY;
    private double _animToY;
    private double _currentY;
    private double _targetY;
    private double _velocityY;
    private double _springOmega = DefaultSpringOmega;
    private bool _initialized;

    private bool _isDragging;
    private Point _dragStartPoint;
    private double _dragStartCurtainY;
    private double _dragTargetY;
    private double _lastDragSampleY;
    private double _lastDragSampleSeconds;
    private double _dragVelocityY;
    private readonly Stopwatch _dragClock = new();

    private enum AnimMode { None, Programmatic, Spring, Dragging }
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
        SizeChanged += OnOverlaySizeChanged;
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
        StopAnimationLoop();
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

    private void OnOverlaySizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (_currentMode != AnimMode.None)
            return;

        var distance = GetSlideDistance();
        if (_vm is not null && !_vm.IsStartPageActive)
        {
            _currentY = -distance;
            _targetY = -distance;
            CurtainTransform.Y = _currentY;
            UpdateCurtainVisuals(_currentY, distance);
            return;
        }

        if (_currentY < 0 || _targetY < 0)
        {
            _currentY = Math.Clamp(_currentY, -distance, 0);
            _targetY = Math.Clamp(_targetY, -distance, 0);
            CurtainTransform.Y = _currentY;
            UpdateCurtainVisuals(_currentY, distance);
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
        if (_vm is null) return;

        if (e.PropertyName == nameof(MainWindowViewModel.IsStartPageActive))
            AnimateCurtain(_vm.IsStartPageActive);
    }

    private double GetSlideDistance()
    {
        var h = Bounds.Height;
        if (h < 16 && TopLevel.GetTopLevel(this) is Window win && win.ClientSize.Height >= 16)
            h = win.ClientSize.Height;
        return h >= 16 ? Math.Ceiling(h) : 900.0;
    }

    private void ApplyInstantState(bool visible)
    {
        StopAnimationLoop();
        _isDragging = false;
        _velocityY = 0;
        var distance = GetSlideDistance();
        _currentY = visible ? 0 : -distance;
        _targetY = _currentY;
        CurtainTransform.Y = _currentY;
        UpdateCurtainVisuals(_currentY, distance);
    }

    private void UpdateCurtainVisuals(double currentY, double distance)
    {
        if (Math.Abs(HomeCurtainRoot.Opacity - 1.0) > 0.001)
            HomeCurtainRoot.Opacity = 1.0;

        var isHidden = _currentMode == AnimMode.None && currentY <= -distance + 0.5;
        var shouldBeVisible = !isHidden;

        if (IsVisible != shouldBeVisible)
            IsVisible = shouldBeVisible;
        if (IsHitTestVisible != shouldBeVisible)
            IsHitTestVisible = shouldBeVisible;
    }

    private void AnimateCurtain(bool show)
    {
        var distance = GetSlideDistance();
        var preservedVelocity = _velocityY;
        StopAnimationLoop();
        _isDragging = false;

        if (show)
        {
            if (!IsVisible)
            {
                _currentY = -distance;
                CurtainTransform.Y = _currentY;
                preservedVelocity = 0;
            }

            if (!IsVisible) IsVisible = true;
            if (!IsHitTestVisible) IsHitTestVisible = true;
            if (Math.Abs(HomeCurtainRoot.Opacity - 1.0) > 0.001) HomeCurtainRoot.Opacity = 1.0;

            _animFromY = _currentY;
            _animToY = 0;
            _targetY = 0;
        }
        else
        {
            if (!IsVisible) return;
            _animFromY = _currentY;
            _animToY = -distance;
            _targetY = -distance;
        }

        if (Math.Abs(_animFromY - _animToY) < 0.5)
        {
            _currentY = _animToY;
            _targetY = _animToY;
            _velocityY = 0;
            CurtainTransform.Y = _currentY;
            UpdateCurtainVisuals(_currentY, distance);
            return;
        }

        // Если пользователь уже тянул/крутил вверх с заметной скоростью — мягко подхватываем инерцию без рывка и обратного отскока
        if (!show && preservedVelocity < -80.0)
        {
            _velocityY = Math.Clamp(preservedVelocity, -1400.0, -120.0);
            _springOmega = GlideSpringOmega;
            _currentMode = AnimMode.Spring;
            _awaitingClockAnchor = true;
            _hasLastFrameTime = false;
            EnsureAnimationLoop();
            return;
        }

        if (show && preservedVelocity > 80.0)
        {
            _velocityY = Math.Clamp(preservedVelocity, 120.0, 1400.0);
            _springOmega = GlideSpringOmega;
            _currentMode = AnimMode.Spring;
            _awaitingClockAnchor = true;
            _hasLastFrameTime = false;
            EnsureAnimationLoop();
            return;
        }

        _velocityY = 0;
        _currentMode = AnimMode.Programmatic;
        _awaitingClockAnchor = true;
        _hasLastFrameTime = false;
        EnsureAnimationLoop();
    }

    private void StartOrContinueSpring(double omega = DefaultSpringOmega)
    {
        _springOmega = omega;
        if (_currentMode == AnimMode.Spring && _isLoopRunning)
            return;

        _currentMode = AnimMode.Spring;
        _awaitingClockAnchor = true;
        _hasLastFrameTime = false;
        EnsureAnimationLoop();
    }

    private void EnsureAnimationLoop()
    {
        if (_isLoopRunning)
            return;

        _isLoopRunning = true;
        ScheduleNextFrame(_frameGeneration);
    }

    private void StopAnimationLoop()
    {
        _frameGeneration++;
        _isLoopRunning = false;
        _awaitingClockAnchor = false;
        _hasLastFrameTime = false;
        _currentMode = AnimMode.None;

        if (_fallbackTimer is not null)
        {
            _fallbackTimer.Stop();
            _fallbackTimer = null;
        }
    }

    private void ScheduleNextFrame(int expectedGeneration)
    {
        if (!_isLoopRunning || expectedGeneration != _frameGeneration)
            return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is not null)
        {
            topLevel.RequestAnimationFrame(frameTime => OnVSyncFrame(frameTime, expectedGeneration));
            return;
        }

        if (_fallbackTimer is null)
        {
            _fallbackTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _fallbackTimer.Tick += (_, _) =>
            {
                if (!_isLoopRunning)
                {
                    _fallbackTimer?.Stop();
                    _fallbackTimer = null;
                    return;
                }
                var now = TimeSpan.FromTicks((long)(Stopwatch.GetTimestamp() * (TimeSpan.TicksPerSecond / (double)Stopwatch.Frequency)));
                OnVSyncFrame(now, _frameGeneration);
            };
            _fallbackTimer.Start();
        }
    }

    private void OnVSyncFrame(TimeSpan frameTime, int generation)
    {
        if (!_isLoopRunning || generation != _frameGeneration || _currentMode == AnimMode.None)
            return;

        double dt;
        if (_awaitingClockAnchor)
        {
            _awaitingClockAnchor = false;
            _animStartTime = frameTime;
            _lastFrameTime = frameTime;
            _hasLastFrameTime = true;

            if (_currentMode == AnimMode.Programmatic)
            {
                ScheduleNextFrame(generation);
                return;
            }

            dt = 1.0 / 60.0;
        }
        else
        {
            dt = _hasLastFrameTime ? (frameTime - _lastFrameTime).TotalSeconds : (1.0 / 60.0);
            _lastFrameTime = frameTime;
            _hasLastFrameTime = true;
            dt = Math.Clamp(dt, 0.001, 0.033);
        }

        var distance = GetSlideDistance();

        if (_currentMode == AnimMode.Programmatic)
        {
            var elapsedMs = (frameTime - _animStartTime).TotalMilliseconds;
            var t = Math.Clamp(elapsedMs / ProgrammaticSlideDurationMs, 0.0, 1.0);
            var eased = EvalSmoothGlideCubicBezier(t);
            var prevY = _currentY;
            _currentY = _animFromY + (_animToY - _animFromY) * eased;
            _velocityY = dt > 0 ? (_currentY - prevY) / dt : 0;

            CurtainTransform.Y = _currentY;

            if (t >= 1.0)
            {
                _currentY = _animToY;
                _targetY = _animToY;
                _velocityY = 0;
                CurtainTransform.Y = _currentY;
                StopAnimationLoop();
                UpdateCurtainVisuals(_currentY, distance);
                return;
            }

            UpdateCurtainVisuals(_currentY, distance);
            ScheduleNextFrame(generation);
            return;
        }

        if (_currentMode == AnimMode.Dragging)
        {
            var followFactor = 1.0 - Math.Exp(-dt * 55.0);
            _currentY += (_dragTargetY - _currentY) * followFactor;
            if (Math.Abs(_dragTargetY - _currentY) < 0.25)
                _currentY = _dragTargetY;

            CurtainTransform.Y = _currentY;
            UpdateCurtainVisuals(_currentY, distance);
            ScheduleNextFrame(generation);
            return;
        }

        if (_currentMode == AnimMode.Spring)
        {
            const double maxStep = 0.008;
            var remaining = dt;
            var stiffness = _springOmega * _springOmega;
            var damping = 2.0 * _springOmega;

            while (remaining > 0)
            {
                var h = Math.Min(remaining, maxStep);
                var displacement = _currentY - _targetY;
                var accel = -stiffness * displacement - damping * _velocityY;
                _velocityY += accel * h;
                _currentY += _velocityY * h;
                remaining -= h;
            }

            if (_currentY > 0)
            {
                _currentY = 0;
                if (_velocityY > 0) _velocityY = 0;
            }
            else if (_currentY < -distance)
            {
                _currentY = -distance;
                if (_velocityY < 0) _velocityY = 0;
            }

            var settled = Math.Abs(_currentY - _targetY) < 0.35 && Math.Abs(_velocityY) < 6.0;
            if (settled)
            {
                _currentY = _targetY;
                _velocityY = 0;
                CurtainTransform.Y = _currentY;
                StopAnimationLoop();
                UpdateCurtainVisuals(_currentY, distance);

                if (_targetY <= -distance * TopAutoDismissRatio && _vm is not null && _vm.IsStartPageActive)
                {
                    _vm.EnterWorkspaceCommand.Execute(null);
                }
                return;
            }

            CurtainTransform.Y = _currentY;
            UpdateCurtainVisuals(_currentY, distance);
            ScheduleNextFrame(generation);
        }
    }

    private static double EvalSmoothGlideCubicBezier(double x)
    {
        if (x <= 0.0) return 0.0;
        if (x >= 1.0) return 1.0;

        // Мягкая кривая скольжения cubic-bezier(0.25, 0.85, 0.25, 1.0) — ровный старт без резкого рывка и бархатная доводка
        const double x1 = 0.25;
        const double y1 = 0.85;
        const double x2 = 0.25;
        const double y2 = 1.00;

        const double cx = 3.0 * x1;
        const double bx = 3.0 * (x2 - x1) - cx;
        const double ax = 1.0 - cx - bx;

        const double cy = 3.0 * y1;
        const double by = 3.0 * (y2 - y1) - cy;
        const double ay = 1.0 - cy - by;

        var u = x;
        for (var i = 0; i < 5; i++)
        {
            var currentX = ((ax * u + bx) * u + cx) * u - x;
            if (Math.Abs(currentX) < 1e-5)
                break;
            var dx = (3.0 * ax * u + 2.0 * bx) * u + cx;
            if (Math.Abs(dx) < 1e-5)
                break;
            u = Math.Clamp(u - currentX / dx, 0.0, 1.0);
        }

        return Math.Clamp(((ay * u + by) * u + cy) * u, 0.0, 1.0);
    }

    private void HomeCurtain_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (_vm is null || !_vm.IsStartPageActive) return;

        e.Handled = true;
        var distance = GetSlideDistance();

        if (_currentMode == AnimMode.Programmatic)
            _targetY = _currentY;

        var step = Math.Clamp(e.Delta.Y * 78.0, -180.0, 180.0);
        var nextTarget = Math.Clamp(_targetY + step, -distance, 0);

        if (e.Delta.Y < 0 && nextTarget <= -distance * TopAutoDismissRatio)
        {
            _velocityY = Math.Min(_velocityY, -450.0);
            _vm.EnterWorkspaceCommand.Execute(null);
            return;
        }

        _targetY = nextTarget;
        StartOrContinueSpring(DefaultSpringOmega);
    }

    private void HomeCurtain_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_vm is null || !_vm.IsStartPageActive) return;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        if (e.Source is Button || (e.Source is Visual v && v.FindAncestorOfType<Button>() is not null))
            return;

        StopAnimationLoop();

        _isDragging = true;
        _dragStartPoint = e.GetPosition(this);
        _dragStartCurtainY = CurtainTransform.Y;
        _currentY = _dragStartCurtainY;
        _dragTargetY = _currentY;
        _targetY = _currentY;
        _velocityY = 0;
        _dragVelocityY = 0;
        _lastDragSampleY = _dragStartPoint.Y;
        _lastDragSampleSeconds = 0;
        _dragClock.Restart();

        _currentMode = AnimMode.Dragging;
        _awaitingClockAnchor = true;
        _hasLastFrameTime = false;
        EnsureAnimationLoop();

        e.Pointer.Capture(HomeCurtainRoot);
        e.Handled = true;
    }

    private void HomeCurtain_PointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDragging) return;

        var currentPoint = e.GetPosition(this);
        var deltaY = currentPoint.Y - _dragStartPoint.Y;
        var distance = GetSlideDistance();

        _dragTargetY = Math.Clamp(_dragStartCurtainY + deltaY, -distance, 0);

        var nowSec = _dragClock.Elapsed.TotalSeconds;
        var dt = nowSec - _lastDragSampleSeconds;
        if (dt >= 0.004)
        {
            var instantVel = (currentPoint.Y - _lastDragSampleY) / dt;
            _dragVelocityY = _dragVelocityY * 0.55 + Math.Clamp(instantVel, -1600.0, 1600.0) * 0.45;
            _lastDragSampleY = currentPoint.Y;
            _lastDragSampleSeconds = nowSec;
        }

        e.Handled = true;
    }

    private void HomeCurtain_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDragging) return;

        _isDragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;

        var distance = GetSlideDistance();
        _currentY = _dragTargetY;
        CurtainTransform.Y = _currentY;

        if (_dragClock.Elapsed.TotalSeconds - _lastDragSampleSeconds > 0.06)
            _dragVelocityY = 0;

        _velocityY = _dragVelocityY;

        if (_dragVelocityY < -420.0 || _currentY <= -distance * DragAutoDismissRatio)
        {
            if (_vm is not null && _vm.EnterWorkspaceCommand.CanExecute(null))
                _vm.EnterWorkspaceCommand.Execute(null);
            else
                AnimateCurtain(false);
        }
        else if (_dragVelocityY > 420.0 && _currentY > -distance * 0.55)
        {
            _targetY = 0;
            StartOrContinueSpring(DefaultSpringOmega);
        }
        else
        {
            _targetY = Math.Clamp(_currentY + _dragVelocityY * 0.08, -distance * DragAutoDismissRatio, 0);
            StartOrContinueSpring(DefaultSpringOmega);
        }
    }

    private void HomeCurtain_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_isDragging)
        {
            _isDragging = false;
            _currentY = _dragTargetY;
            _targetY = _currentY;
            _velocityY = 0;
            StopAnimationLoop();
            UpdateCurtainVisuals(_currentY, GetSlideDistance());
        }
    }

    private void HomeCurtain_KeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null || !_vm.IsStartPageActive) return;

        var distance = GetSlideDistance();
        if (e.Key is Key.Down or Key.PageDown)
        {
            e.Handled = true;
            if (_currentMode == AnimMode.Programmatic)
                _targetY = _currentY;
            var nextTarget = Math.Clamp(_targetY - 140.0, -distance, 0);
            if (nextTarget <= -distance * TopAutoDismissRatio)
            {
                _velocityY = -450.0;
                _vm.EnterWorkspaceCommand.Execute(null);
                return;
            }
            _targetY = nextTarget;
            StartOrContinueSpring(DefaultSpringOmega);
        }
        else if (e.Key is Key.Up or Key.PageUp)
        {
            e.Handled = true;
            if (_currentMode == AnimMode.Programmatic)
                _targetY = _currentY;
            _targetY = Math.Clamp(_targetY + 140.0, -distance, 0);
            StartOrContinueSpring(DefaultSpringOmega);
        }
    }

    private void ExitButton_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is Window window)
            window.Close();
    }
}
