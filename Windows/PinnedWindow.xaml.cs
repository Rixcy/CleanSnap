using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CleanSnap.Models;
using CleanSnap.Services;

namespace CleanSnap.Windows;

public partial class PinnedWindow : Window
{
    private const double FrameMarginTotal = 24.0; // 12px shadow margin on each side
    private const double BorderOverhead = 3.0;    // 1.5px border on each side
    private const double MinZoom = 0.2;
    private const double MaxZoom = 8.0;

    private readonly CaptureResult _capture;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _statusTimer;
    private readonly Rect? _growFrom;

    private double _baseDipWidth;
    private double _baseDipHeight;
    private double _windowScale = 1.0; // Scale applied to the window frame itself
    private double _innerScale = 1.0;  // Extra zoom inside the frame when larger than screen or Ctrl+Scroll
    private double _panX;
    private double _panY;

    private bool _isPanning;
    private System.Windows.Point _panStartPoint;
    private double _panStartX;
    private double _panStartY;

    private bool _isExternalDragPending;
    private System.Windows.Point _externalDragStartScreen;
    private DateTime _lastClickTime = DateTime.MinValue;

    public CaptureResult Capture => _capture;

    /// <param name="growFrom">Thumbnail bounds in DIPs that the window appears to grow out of.</param>
    /// <param name="enlarge">Opens small captures at no less than twice the thumbnail size, instead of 100%.</param>
    public PinnedWindow(
        CaptureResult capture,
        AppSettings settings,
        System.Windows.Point? initialLocationDip = null,
        Rect? growFrom = null,
        bool enlarge = false)
    {
        InitializeComponent();
        _capture = capture;
        _settings = settings;
        _growFrom = growFrom;

        PinnedImage.Source = capture.Image;

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            StatusBadge.Visibility = Visibility.Collapsed;
        };

        // Compute base 100% size in DIPs using primary monitor DPI estimate, refined on Loaded
        double dpiScale = GetEstimatedDpiScale();
        _baseDipWidth = Math.Max(40, capture.PixelWidth / dpiScale);
        _baseDipHeight = Math.Max(40, capture.PixelHeight / dpiScale);

        double maxInitW = SystemParameters.WorkArea.Width * 0.72;
        double maxInitH = SystemParameters.WorkArea.Height * 0.72;
        double openScale = enlarge && growFrom is { } thumbnail
            ? Math.Max(1.0, 2.0 * thumbnail.Width / _baseDipWidth)
            : 1.0;
        double fitScale = Math.Min(openScale, Math.Min(maxInitW / _baseDipWidth, maxInitH / _baseDipHeight));
        _windowScale = Math.Clamp(fitScale, MinZoom, MaxZoom);

        Width = _baseDipWidth * _windowScale + FrameMarginTotal + BorderOverhead;
        Height = _baseDipHeight * _windowScale + FrameMarginTotal + BorderOverhead;

        if (initialLocationDip.HasValue)
        {
            Left = initialLocationDip.Value.X;
            Top = initialLocationDip.Value.Y;
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Left + (wa.Width - Width) / 2.0;
            Top = wa.Top + (wa.Height - Height) / 2.0;
        }

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle | NativeMethods.WS_EX_TOOLWINDOW);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Refine 100% DIP size with exact monitor DPI
        var dpi = VisualTreeHelper.GetDpi(this);
        _baseDipWidth = Math.Max(40, _capture.PixelWidth / dpi.DpiScaleX);
        _baseDipHeight = Math.Max(40, _capture.PixelHeight / dpi.DpiScaleY);

        ApplyZoomVisuals(keepCenter: false);
        ClampToVirtualDesktop();
        ShowStatus($"{Math.Round(TotalZoom * 100)}%");
        if (_growFrom is { } thumbnail)
            PlayGrowAnimation(thumbnail);
    }

    private void PlayGrowAnimation(Rect thumbnail)
    {
        double frameWidth = Width - FrameMarginTotal;
        double frameHeight = Height - FrameMarginTotal;
        double startScale = Math.Clamp(thumbnail.Width / frameWidth, 0.1, 1.0);

        // Anchor on the part of the frame nearest the card, so it opens from that direction
        var scale = new ScaleTransform
        {
            CenterX = Math.Clamp(thumbnail.X + thumbnail.Width / 2 - Left - FrameMarginTotal / 2, 0, frameWidth),
            CenterY = Math.Clamp(thumbnail.Y + thumbnail.Height / 2 - Top - FrameMarginTotal / 2, 0, frameHeight)
        };
        FrameBorder.RenderTransform = scale;

        var grow = new DoubleAnimation(startScale, 1.0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        FrameBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
    }

    private double TotalZoom => _windowScale * _innerScale;

    private static double GetEstimatedDpiScale()
    {
        try
        {
            using var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero);
            return g.DpiX / 96.0;
        }
        catch
        {
            return 1.0;
        }
    }

    private void SetTotalZoom(double targetTotalZoom, bool zoomInsideFrameOnly = false)
    {
        targetTotalZoom = Math.Clamp(targetTotalZoom, MinZoom, MaxZoom);

        if (zoomInsideFrameOnly)
        {
            // Keep window size fixed and zoom inside viewport
            double newInner = Math.Clamp(targetTotalZoom / _windowScale, 1.0, MaxZoom / _windowScale);
            if (targetTotalZoom < _windowScale)
            {
                // Allow shrinking the window if user zooms below current frame scale
                _windowScale = Math.Max(MinZoom, targetTotalZoom);
                _innerScale = 1.0;
            }
            else
            {
                _innerScale = newInner;
            }
        }
        else
        {
            // Grow/shrink the pinned window smoothly up to 85% of the screen, then zoom inside the viewport!
            var wa = SystemParameters.WorkArea;
            double maxFrameW = Math.Max(320, wa.Width * 0.85 - FrameMarginTotal - BorderOverhead);
            double maxFrameH = Math.Max(240, wa.Height * 0.85 - FrameMarginTotal - BorderOverhead);
            double maxWindowScale = Math.Min(maxFrameW / _baseDipWidth, maxFrameH / _baseDipHeight);

            if (targetTotalZoom <= maxWindowScale)
            {
                _windowScale = targetTotalZoom;
                _innerScale = 1.0;
                _panX = 0;
                _panY = 0;
            }
            else
            {
                _windowScale = Math.Max(MinZoom, maxWindowScale);
                _innerScale = Math.Clamp(targetTotalZoom / _windowScale, 1.0, MaxZoom / _windowScale);
            }
        }

        ApplyZoomVisuals(keepCenter: true);
        ShowStatus(_innerScale > 1.01
            ? $"{Math.Round(TotalZoom * 100)}%  (drag to pan)"
            : $"{Math.Round(TotalZoom * 100)}%");
    }

    private void ApplyZoomVisuals(bool keepCenter)
    {
        double centerX = Left + Width / 2.0;
        double centerY = Top + Height / 2.0;

        double newWidth = Math.Max(140, _baseDipWidth * _windowScale + FrameMarginTotal + BorderOverhead);
        double newHeight = Math.Max(90, _baseDipHeight * _windowScale + FrameMarginTotal + BorderOverhead);

        Width = newWidth;
        Height = newHeight;

        if (keepCenter)
        {
            Left = centerX - newWidth / 2.0;
            Top = centerY - newHeight / 2.0;
            ClampToVirtualDesktop();
        }

        // Clamp pan offsets to zoomed image bounds
        ClampPan();
        ImageScaleTransform.ScaleX = _innerScale;
        ImageScaleTransform.ScaleY = _innerScale;
        ImageTranslateTransform.X = _panX;
        ImageTranslateTransform.Y = _panY;

        // Use crisp pixel-sharp nearest neighbor when zoomed in past 220%
        RenderOptions.SetBitmapScalingMode(
            PinnedImage,
            TotalZoom >= 2.2 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);

        ZoomLabelButton.Content = $"{Math.Round(TotalZoom * 100)}%";
        Viewport.Cursor = _innerScale > 1.01 ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.SizeAll;
    }

    private void ClampPan()
    {
        if (_innerScale <= 1.001)
        {
            _panX = 0;
            _panY = 0;
            return;
        }

        double contentW = Math.Max(1, Width - FrameMarginTotal - BorderOverhead);
        double contentH = Math.Max(1, Height - FrameMarginTotal - BorderOverhead);
        double maxPanX = contentW * (_innerScale - 1.0) / 2.0;
        double maxPanY = contentH * (_innerScale - 1.0) / 2.0;

        _panX = Math.Clamp(_panX, -maxPanX, maxPanX);
        _panY = Math.Clamp(_panY, -maxPanY, maxPanY);
    }

    private void ClampToVirtualDesktop()
    {
        double vLeft = SystemParameters.VirtualScreenLeft;
        double vTop = SystemParameters.VirtualScreenTop;
        double vRight = vLeft + SystemParameters.VirtualScreenWidth;
        double vBottom = vTop + SystemParameters.VirtualScreenHeight;

        const double visibleEdge = 60;
        Left = Math.Clamp(Left, vLeft - Width + visibleEdge, vRight - visibleEdge);
        Top = Math.Clamp(Top, vTop - Height + visibleEdge, vBottom - visibleEdge);
    }

    private void ShowStatus(string text)
    {
        StatusBadgeText.Text = text;
        StatusBadge.Visibility = Visibility.Visible;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    private void FrameBorder_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;

        // Shift + Scroll adjusts window opacity
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            double delta = e.Delta > 0 ? 0.08 : -0.08;
            Opacity = Math.Clamp(Opacity + delta, 0.2, 1.0);
            ShowStatus($"Opacity {Math.Round(Opacity * 100)}%");
            return;
        }

        double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
        bool insideOnly = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        SetTotalZoom(TotalZoom * factor, zoomInsideFrameOnly: insideOnly);
    }

    private void Viewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Double-click toggles between 100% actual size and 200% zoom
        if ((DateTime.UtcNow - _lastClickTime).TotalMilliseconds < 300)
        {
            _lastClickTime = DateTime.MinValue;
            if (Math.Abs(TotalZoom - 1.0) > 0.05)
            {
                _panX = 0;
                _panY = 0;
                SetTotalZoom(1.0);
            }
            else
            {
                SetTotalZoom(2.0);
            }
            return;
        }
        _lastClickTime = DateTime.UtcNow;

        // If zoomed inside viewport (and Alt not held), pan the image; otherwise drag the pinned window!
        if (_innerScale > 1.01 && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            _isPanning = true;
            _panStartPoint = e.GetPosition(Viewport);
            _panStartX = _panX;
            _panStartY = _panY;
            Viewport.CaptureMouse();
            return;
        }

        try
        {
            DragMove();
        }
        catch { }
    }

    private void Viewport_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isPanning || e.LeftButton != MouseButtonState.Pressed)
            return;

        var pos = e.GetPosition(Viewport);
        _panX = _panStartX + (pos.X - _panStartPoint.X);
        _panY = _panStartY + (pos.Y - _panStartPoint.Y);
        ClampPan();
        ImageTranslateTransform.X = _panX;
        ImageTranslateTransform.Y = _panY;
    }

    private void Viewport_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isPanning)
        {
            _isPanning = false;
            Viewport.ReleaseMouseCapture();
        }
    }

    private void Viewport_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            Close();
            e.Handled = true;
        }
    }

    private void HoverToolbar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.Controls.Button)
            return;

        try
        {
            DragMove();
        }
        catch { }
    }

    private void Window_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        HoverToolbar.IsHitTestVisible = true;
        HoverToolbar.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)));
    }

    private void Window_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        HoverToolbar.IsHitTestVisible = false;
        HoverToolbar.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(180)));
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.OemPlus || e.Key == Key.Add)
        {
            SetTotalZoom(TotalZoom * 1.2);
            e.Handled = true;
        }
        else if (e.Key == Key.OemMinus || e.Key == Key.Subtract)
        {
            SetTotalZoom(TotalZoom / 1.2);
            e.Handled = true;
        }
        else if (e.Key == Key.D0 || e.Key == Key.NumPad0)
        {
            _panX = 0;
            _panY = 0;
            SetTotalZoom(1.0);
            e.Handled = true;
        }
        else if (e.Key == Key.C && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            CopyImage("Copied!");
            e.Handled = true;
        }
    }

    private void DragFileButton_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _isExternalDragPending = true;
        _externalDragStartScreen = PointToScreen(e.GetPosition(this));
    }

    private void DragFileButton_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_isExternalDragPending || e.LeftButton != MouseButtonState.Pressed)
        {
            _isExternalDragPending = false;
            return;
        }

        var current = PointToScreen(e.GetPosition(this));
        double dx = current.X - _externalDragStartScreen.X;
        double dy = current.Y - _externalDragStartScreen.Y;
        if (Math.Sqrt(dx * dx + dy * dy) > 4)
        {
            _isExternalDragPending = false;
            ScreenshotStorageService.StartExternalFileDrag(DragFileButton, _capture, _settings);
        }
    }

    // Toolbar buttons
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetTotalZoom(TotalZoom / 1.2);
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetTotalZoom(TotalZoom * 1.2);
    private void ZoomReset_Click(object sender, RoutedEventArgs e) { _panX = 0; _panY = 0; SetTotalZoom(1.0); }
    private void Copy_Click(object sender, RoutedEventArgs e) => CopyImage("Copied!");
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    // Context menu actions
    private void MenuZoomIn_Click(object sender, RoutedEventArgs e) => SetTotalZoom(TotalZoom * 1.25);
    private void MenuZoomOut_Click(object sender, RoutedEventArgs e) => SetTotalZoom(TotalZoom / 1.25);
    private void MenuZoomReset_Click(object sender, RoutedEventArgs e) { _panX = 0; _panY = 0; SetTotalZoom(1.0); }

    private void MenuZoomPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem item && double.TryParse(item.Tag?.ToString(), System.Globalization.CultureInfo.InvariantCulture, out double preset))
        {
            _panX = 0;
            _panY = 0;
            SetTotalZoom(preset);
        }
    }

    private void MenuOpacity_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem item && double.TryParse(item.Tag?.ToString(), System.Globalization.CultureInfo.InvariantCulture, out double op))
        {
            Opacity = Math.Clamp(op, 0.2, 1.0);
            ShowStatus($"Opacity {Math.Round(Opacity * 100)}%");
        }
    }

    private void MenuAlwaysOnTop_Click(object sender, RoutedEventArgs e)
    {
        Topmost = MenuAlwaysOnTop.IsChecked;
        ShowStatus(Topmost ? "Always on Top" : "Normal Window");
    }

    private void MenuCopyImage_Click(object sender, RoutedEventArgs e) => CopyImage("Copied image!");

    private async void CopyImage(string status)
    {
        if (await ScreenshotStorageService.CopyImageInBackground(_capture))
            ShowStatus(status);
    }

    private void MenuCopyFile_Click(object sender, RoutedEventArgs e)
    {
        string path = ScreenshotStorageService.EnsureFileOnDisk(_capture, _settings);
        ScreenshotStorageService.CopyFileToClipboard(path);
        ShowStatus("Copied file!");
    }

    private void MenuEdit_Click(object sender, RoutedEventArgs e) => new EditorWindow(_capture, _settings).Show();

    private void MenuSaveAs_Click(object sender, RoutedEventArgs e)
    {
        string? saved = ScreenshotStorageService.SaveAsDialog(_capture, _settings, this);
        if (!string.IsNullOrEmpty(saved))
            ShowStatus("Saved!");
    }

    private void MenuShowInExplorer_Click(object sender, RoutedEventArgs e)
    {
        string path = ScreenshotStorageService.EnsureFileOnDisk(_capture, _settings);
        ScreenshotStorageService.ShowInExplorer(path);
    }

    private void MenuClose_Click(object sender, RoutedEventArgs e) => Close();
}
