using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CleanSnap.Models;
using CleanSnap.Services;

namespace CleanSnap.Windows;

public partial class QuickAccessOverlayWindow : Window
{
    private const int WmMouseHWheel = 0x020E;

    private readonly CaptureResult _capture;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _toastTimer;
    private readonly DispatcherTimer? _autoDismissTimer;

    private bool _isPointerDown;
    private QuickAccessDragMode _dragMode = QuickAccessDragMode.None;
    private bool _isExternalDragging;
    private bool _isDismissing;
    private System.Windows.Point _pointerDownScreen;
    private System.Windows.Point _lastMoveScreen;
    private DateTime _lastMoveTime;
    private double _lastHorizontalVelocityDipPerSec;
    private System.Windows.Point _windowOriginAtDragStart;
    private System.Windows.Point _dockedPosition;
    private DateTime _lastClickTime = DateTime.MinValue;

    private bool IsDraggingWindow => _dragMode is QuickAccessDragMode.SwipeDismiss or QuickAccessDragMode.PinWindow;

    private int _hWheelAccum;
    private DateTime _lastHWheelTime = DateTime.MinValue;
    private HwndSource? _hwndSource;
    private double _previewScale = 1;

    public CaptureResult Capture => _capture;

    public event Action<QuickAccessOverlayWindow, System.Windows.Point?>? PinRequested;
    public event Action<QuickAccessOverlayWindow>? ZoomRequested;
    public event Action? PreviewResized;
    public event Action<QuickAccessOverlayWindow>? Dismissed;

    /// <summary>Where the thumbnail sits on screen in DIPs, so the zoomed window can grow out of it.</summary>
    public Rect ThumbnailBounds
    {
        get
        {
            var offset = PreviewImage.TranslatePoint(new System.Windows.Point(0, 0), this);
            return new Rect(Left + offset.X, Top + offset.Y, PreviewImage.ActualWidth, PreviewImage.ActualHeight);
        }
    }

    public QuickAccessOverlayWindow(CaptureResult capture, AppSettings settings)
    {
        InitializeComponent();
        _capture = capture;
        _settings = settings;

        PreviewImage.Source = capture.Image;
        DimensionsBadgeText.Text = capture.DimensionsText;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBadge.Visibility = Visibility.Collapsed;
        };

        if (settings.AutoDismissSeconds > 0)
        {
            _autoDismissTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(settings.AutoDismissSeconds) };
            OverlayContextMenu.Opened += (_, _) => _autoDismissTimer.Stop();
            OverlayContextMenu.Closed += (_, _) => { if (IsLoaded && !IsMouseOver) _autoDismissTimer.Start(); };
            _autoDismissTimer.Tick += (_, _) =>
            {
                _autoDismissTimer.Stop();
                CloseAndNotify();
            };
        }

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) => _autoDismissTimer?.Start();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle | NativeMethods.WS_EX_TOOLWINDOW);

        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmMouseHWheel && !_isDismissing && !IsDraggingWindow && !_isExternalDragging)
        {
            short delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
            if ((DateTime.UtcNow - _lastHWheelTime).TotalMilliseconds > 280)
                _hWheelAccum = 0;

            _lastHWheelTime = DateTime.UtcNow;
            _hWheelAccum += delta;

            // Two-finger horizontal swipe toward the docked screen edge dismisses smoothly
            bool swipedTowardEdge = _settings.IsRightCorner
                ? _hWheelAccum >= 120
                : _hWheelAccum <= -120;

            if (swipedTowardEdge)
            {
                _hWheelAccum = 0;
                handled = true;
                SwipeOutAndDismiss();
            }
        }

        return IntPtr.Zero;
    }

    private void CardBorder_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_isDismissing || _isPointerDown || _isExternalDragging || e.Delta == 0) return;

        var area = SystemParameters.WorkArea;
        double limit = Math.Min((area.Width - 24) / Width, (area.Height - 24) / ActualHeight);
        double scale = Math.Clamp(_previewScale * Math.Min(limit, Math.Pow(1.15, e.Delta / 120.0)), 0.75, 3);
        double factor = scale / _previewScale;
        _previewScale = scale;

        // Keep the picture clear until the pointer returns for the hover actions.
        HoverLayer.Visibility = DimensionsBadge.Visibility = Visibility.Collapsed;
        PreviewSurface.MaxHeight *= factor;
        PreviewImage.MaxHeight *= factor;
        Width *= factor;
        UpdateLayout();
        PreviewResized?.Invoke();
    }

    public void SetDockedPosition(double left, double top, bool animate = true)
    {
        _dockedPosition = new System.Windows.Point(left, top);
        if (IsDraggingWindow || _isExternalDragging || _isDismissing) return;

        if (!animate || !IsLoaded)
        {
            Left = left;
            Top = top;
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            return;
        }

        var topAnim = new DoubleAnimation(top, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var leftAnim = new DoubleAnimation(left, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(TopProperty, topAnim);
        BeginAnimation(LeftProperty, leftAnim);
    }

    public void PlayEntranceAnimation(double targetLeft, double targetTop, bool fromTop = false)
    {
        _dockedPosition = new System.Windows.Point(targetLeft, targetTop);
        double offset = fromTop ? -26 : 26;
        Left = targetLeft;
        Top = targetTop + offset;
        Opacity = 0;

        var topAnim = new DoubleAnimation(targetTop + offset, targetTop, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        var fadeAnim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200));

        BeginAnimation(TopProperty, topAnim);
        BeginAnimation(OpacityProperty, fadeAnim);
    }

    /// <summary>
    /// Stops running animations with the card exactly where it is. Clearing an animation alone would drop
    /// back to the value underneath it, which after the entrance is an opacity of 0.
    /// </summary>
    private void FreezeAnimations()
    {
        foreach (var property in new[] { LeftProperty, TopProperty, OpacityProperty })
        {
            SetValue(property, GetValue(property));
            BeginAnimation(property, null);
        }
    }

    private void SwipeOutAndDismiss()
    {
        if (_isDismissing) return;
        _isDismissing = true;
        _autoDismissTimer?.Stop();
        _toastTimer.Stop();
        FreezeAnimations();

        double direction = _settings.IsRightCorner ? 1.0 : -1.0;
        double targetLeft = _dockedPosition.X + direction * (Width + 40);

        var slideAnim = new DoubleAnimation(Left, targetLeft, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        var fadeAnim = new DoubleAnimation(Opacity, 0.0, TimeSpan.FromMilliseconds(150));

        slideAnim.Completed += (_, _) =>
        {
            Dismissed?.Invoke(this);
            Close();
        };

        BeginAnimation(LeftProperty, slideAnim);
        BeginAnimation(OpacityProperty, fadeAnim);
    }

    internal void ShowToast(string message)
    {
        if (_isDismissing) return;
        ToastText.Text = message;
        ToastBadge.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private void Window_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _autoDismissTimer?.Stop();
        SetActionsVisible(!IsDraggingWindow && !_isExternalDragging && !_isDismissing);
    }

    private void Window_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        SetActionsVisible(false);
        if (!IsDraggingWindow && !_isExternalDragging && !OverlayContextMenu.IsOpen)
            _autoDismissTimer?.Start();
    }

    /// <summary>Shows the dimmed hover layer with its buttons; the dimensions badge steps aside while it is up.</summary>
    private void SetActionsVisible(bool visible)
    {
        HoverLayer.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        DimensionsBadge.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PreviewSurface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isDismissing) return;

        // Double-click pins immediately
        if ((DateTime.UtcNow - _lastClickTime).TotalMilliseconds < 320)
        {
            _lastClickTime = DateTime.MinValue;
            PinAt(null);
            return;
        }
        _lastClickTime = DateTime.UtcNow;

        // Stop any running position/opacity animations so manual drag/swipe works cleanly
        FreezeAnimations();
        Opacity = 1.0;

        _isPointerDown = true;
        _dragMode = QuickAccessDragMode.None;
        _pointerDownScreen = PointToScreen(e.GetPosition(this));
        _lastMoveScreen = _pointerDownScreen;
        _lastMoveTime = DateTime.UtcNow;
        _lastHorizontalVelocityDipPerSec = 0;
        _windowOriginAtDragStart = new System.Windows.Point(Left, Top);
        PreviewSurface.CaptureMouse();
    }

    private void PreviewSurface_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isPointerDown || _isDismissing || _isExternalDragging || e.LeftButton != MouseButtonState.Pressed)
            return;

        var currentScreen = PointToScreen(e.GetPosition(this));
        double dxPhys = currentScreen.X - _pointerDownScreen.X;
        double dyPhys = currentScreen.Y - _pointerDownScreen.Y;
        var dpi = VisualTreeHelper.GetDpi(this);
        double dxDip = dxPhys / dpi.DpiScaleX;
        double dyDip = dyPhys / dpi.DpiScaleY;

        if (_dragMode == QuickAccessDragMode.None)
        {
            var mode = QuickAccessDragGesture.ClassifyStart(
                dxDip,
                dyDip,
                _settings.IsRightCorner,
                Keyboard.Modifiers.HasFlag(ModifierKeys.Control));

            if (mode == QuickAccessDragMode.None)
                return;

            if (mode == QuickAccessDragMode.ExternalFileDrag)
            {
                _lastClickTime = DateTime.MinValue;
                RunExternalFileDrag();
                return;
            }

            _lastClickTime = DateTime.MinValue;
            _dragMode = mode;
            _autoDismissTimer?.Stop();
            SetActionsVisible(false);
        }

        // Track instantaneous horizontal velocity for crisp flick-to-dismiss
        var now = DateTime.UtcNow;
        double dt = (now - _lastMoveTime).TotalSeconds;
        if (dt > 0.004)
        {
            double stepDxDip = (currentScreen.X - _lastMoveScreen.X) / dpi.DpiScaleX;
            _lastHorizontalVelocityDipPerSec = stepDxDip / dt;
            _lastMoveScreen = currentScreen;
            _lastMoveTime = now;
        }

        if (_dragMode == QuickAccessDragMode.SwipeDismiss)
        {
            // Glide smoothly along the edge rail while fading out
            double edgePush = Math.Max(0, QuickAccessDragGesture.EdgePush(dxDip, _settings.IsRightCorner));
            double clampedDxDip = _settings.IsRightCorner ? edgePush : -edgePush;
            Left = _windowOriginAtDragStart.X + clampedDxDip;
            Top = _windowOriginAtDragStart.Y + dyDip * 0.2;
            Opacity = Math.Clamp(1.0 - (edgePush / 200.0), 0.35, 1.0);

            DragPinHint.Visibility = Visibility.Collapsed;
            SwipeDismissHintText.Text = _settings.IsRightCorner ? "Release to dismiss →" : "← Release to dismiss";
            SwipeDismissHint.Visibility = edgePush >= 44 ? Visibility.Visible : Visibility.Collapsed;
            CardBorder.BorderBrush = edgePush >= 44
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(239, 68, 68))
                : new SolidColorBrush(System.Windows.Media.Color.FromArgb(120, 239, 68, 68));
        }
        else if (_dragMode == QuickAccessDragMode.PinWindow)
        {
            // Ctrl+Drag moves card onto screen to pin at drop location
            Left = _windowOriginAtDragStart.X + dxDip;
            Top = _windowOriginAtDragStart.Y + dyDip;
            Opacity = 1.0;

            double movedFromDock = Math.Sqrt(
                Math.Pow(Left - _dockedPosition.X, 2) +
                Math.Pow(Top - _dockedPosition.Y, 2));

            bool farEnoughToPin = movedFromDock > QuickAccessDragGesture.PinDistanceThresholdDip;
            SwipeDismissHint.Visibility = Visibility.Collapsed;
            DragPinHint.Visibility = farEnoughToPin ? Visibility.Visible : Visibility.Collapsed;
            CardBorder.BorderBrush = farEnoughToPin
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(56, 189, 248))
                : new SolidColorBrush(System.Windows.Media.Color.FromArgb(61, 255, 255, 255));
        }
    }

    private void RunExternalFileDrag()
    {
        _isPointerDown = false;
        _dragMode = QuickAccessDragMode.None;
        _isExternalDragging = true;
        _autoDismissTimer?.Stop();
        SetActionsVisible(false);
        PreviewSurface.ReleaseMouseCapture();

        System.Windows.DragDropEffects effect = System.Windows.DragDropEffects.None;
        try
        {
            effect = ScreenshotStorageService.StartExternalFileDrag(PreviewSurface, _capture, _settings);
        }
        finally
        {
            _isExternalDragging = false;
        }

        if (_isDismissing)
            return;

        if (effect != System.Windows.DragDropEffects.None)
        {
            CloseAndNotify();
            return;
        }

        // Ensure the card settles cleanly if grabbed mid-entrance animation
        BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)));
        SetDockedPosition(_dockedPosition.X, _dockedPosition.Y, animate: true);

        if (IsMouseOver)
            SetActionsVisible(true);
        else
            _autoDismissTimer?.Start();
    }

    private void PreviewSurface_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPointerDown) return;
        _isPointerDown = false;
        var mode = _dragMode;
        _dragMode = QuickAccessDragMode.None;
        PreviewSurface.ReleaseMouseCapture();

        if (mode is QuickAccessDragMode.SwipeDismiss or QuickAccessDragMode.PinWindow)
        {
            ResetDragVisuals();

            double dxDip = Left - _dockedPosition.X;
            double edgePush = QuickAccessDragGesture.EdgePush(dxDip, _settings.IsRightCorner);
            double edgeVelocity = _settings.IsRightCorner
                ? _lastHorizontalVelocityDipPerSec
                : -_lastHorizontalVelocityDipPerSec;

            if (mode == QuickAccessDragMode.SwipeDismiss &&
                QuickAccessDragGesture.ShouldDismissOnSwipeRelease(edgePush, edgeVelocity))
            {
                SwipeOutAndDismiss();
                return;
            }

            // Restore opacity if swipe was cancelled mid-way
            BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)));

            double movedFromDock = Math.Sqrt(
                Math.Pow(Left - _dockedPosition.X, 2) +
                Math.Pow(Top - _dockedPosition.Y, 2));

            if (mode == QuickAccessDragMode.PinWindow &&
                QuickAccessDragGesture.ShouldPinOnRelease(movedFromDock, edgePush))
            {
                // Detach into a zoomable pinned window right where the user dropped it
                PinAt(new System.Windows.Point(Left, Top));
                return;
            }

            // Snap smoothly back to docked corner
            SetDockedPosition(_dockedPosition.X, _dockedPosition.Y, animate: true);
            return;
        }

        // A plain click zooms the screenshot; the card finishes docking if it was clicked mid-animation
        SetDockedPosition(_dockedPosition.X, _dockedPosition.Y, animate: true);
        ZoomRequested?.Invoke(this);
    }

    private void PreviewSurface_LostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isPointerDown) return;
        _isPointerDown = false;
        bool wasDraggingWindow = IsDraggingWindow;
        _dragMode = QuickAccessDragMode.None;

        if (wasDraggingWindow && !_isDismissing)
        {
            ResetDragVisuals();
            BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)));
            SetDockedPosition(_dockedPosition.X, _dockedPosition.Y, animate: true);
        }
    }

    private void ResetDragVisuals()
    {
        DragPinHint.Visibility = Visibility.Collapsed;
        SwipeDismissHint.Visibility = Visibility.Collapsed;
        CardBorder.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(61, 255, 255, 255));
    }

    // Copy closes the card like CleanShot X; Alt+click copies and keeps it open.
    private async void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        var copying = ScreenshotStorageService.CopyImageInBackground(_capture);
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            CloseAndNotify();
        else if (await copying)
            ShowToast("Copied to clipboard");
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e) => SaveAs();

    private void DeleteButton_Click(object sender, RoutedEventArgs e) => DeleteFileAndDismiss();

    private void PinButton_Click(object sender, RoutedEventArgs e) => PinAt(null);

    private void FolderButton_Click(object sender, RoutedEventArgs e)
    {
        string path = ScreenshotStorageService.EnsureFileOnDisk(_capture, _settings);
        ScreenshotStorageService.ShowInExplorer(path);
    }

    private void DismissButton_Click(object sender, RoutedEventArgs e) => CloseAndNotify();

    // Context menu handlers
    private async void MenuCopyImage_Click(object sender, RoutedEventArgs e)
    {
        if (await ScreenshotStorageService.CopyImageInBackground(_capture))
            ShowToast("Copied image");
    }

    private void MenuCopyFile_Click(object sender, RoutedEventArgs e)
    {
        string path = ScreenshotStorageService.EnsureFileOnDisk(_capture, _settings);
        ScreenshotStorageService.CopyFileToClipboard(path);
        ShowToast("Copied file");
    }

    private void MenuCopyPath_Click(object sender, RoutedEventArgs e)
    {
        string path = ScreenshotStorageService.EnsureFileOnDisk(_capture, _settings);
        ScreenshotStorageService.CopyFilePathToClipboard(path);
        ShowToast("Copied path");
    }

    private void MenuEdit_Click(object sender, RoutedEventArgs e) => new EditorWindow(_capture, _settings).Show();

    private void MenuPin_Click(object sender, RoutedEventArgs e) => PinAt(null);

    private void MenuSaveAs_Click(object sender, RoutedEventArgs e) => SaveAs();

    private void MenuOpenViewer_Click(object sender, RoutedEventArgs e)
    {
        string path = ScreenshotStorageService.EnsureFileOnDisk(_capture, _settings);
        ScreenshotStorageService.OpenInDefaultViewer(path);
    }

    private void MenuShowInExplorer_Click(object sender, RoutedEventArgs e)
    {
        string path = ScreenshotStorageService.EnsureFileOnDisk(_capture, _settings);
        ScreenshotStorageService.ShowInExplorer(path);
    }

    private void MenuSettings_Click(object sender, RoutedEventArgs e) => ((App)App.Current).OpenSettings();

    private void MenuDelete_Click(object sender, RoutedEventArgs e) => DeleteFileAndDismiss();

    private void MenuDismiss_Click(object sender, RoutedEventArgs e) => CloseAndNotify();

    private void SaveAs()
    {
        string? saved = ScreenshotStorageService.SaveAsDialog(_capture, _settings, this);
        if (!string.IsNullOrEmpty(saved))
            ShowToast("Saved!");
    }

    private void DeleteFileAndDismiss()
    {
        ScreenshotStorageService.DeleteInBackground(_capture);
        CloseAndNotify();
    }

    private void PinAt(System.Windows.Point? screenDipLocation)
    {
        PinRequested?.Invoke(this, screenDipLocation);
        CloseAndNotify();
    }

    internal void CloseAndNotify()
    {
        if (_isDismissing) return;
        _isDismissing = true;
        _hwndSource?.RemoveHook(WndProc);
        _autoDismissTimer?.Stop();
        _toastTimer.Stop();
        Dismissed?.Invoke(this);
        Close();
    }
}
