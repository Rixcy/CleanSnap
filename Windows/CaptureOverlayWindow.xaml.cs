using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CleanSnap.Models;
using CleanSnap.Services;

namespace CleanSnap.Windows;

public partial class CaptureOverlayWindow : Window
{
    private const int LoupePatchSize = 17; // 17x17 physical pixels centered on cursor

    private static readonly SolidColorBrush HoverVeilBrush = CreateFrozenBrush(52, 0, 0, 0);
    private static readonly SolidColorBrush WindowTint = CreateFrozenBrush(40, 56, 189, 248);
    private static readonly SolidColorBrush DragVeilBrush = CreateFrozenBrush(128, 0, 0, 0);

    private readonly VirtualScreenSnapshot _snapshot;
    private readonly AppSettings _settings;
    private readonly WriteableBitmap _loupeBitmap;
    private readonly byte[] _loupeBuffer;
    private readonly SolidColorBrush _swatchBrush = new();

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private bool _isDragging;
    private readonly CaptureSelectionMode _mode = new();
    private readonly List<CaptureTarget> _windows = WindowPicker.Snapshot();
    private readonly bool _recording;
    private CaptureTarget? _hovered;
    private nint _pressedWindow;
    private System.Windows.Point _dragStartDip;
    private System.Windows.Point _currentDip;
    private bool _framePending;
    private Rect _selectionDip;
    private DateTime _hexCopiedUntil = DateTime.MinValue;

    public CaptureTarget? Result { get; private set; }

    public CaptureOverlayWindow(VirtualScreenSnapshot snapshot, AppSettings settings, bool recording)
    {
        InitializeComponent();
        _snapshot = snapshot;
        _settings = settings;
        _recording = recording;

        BackdropImage.Source = _snapshot.Bitmap;
        SelectionBrush.ImageSource = _snapshot.Bitmap;
        DimOverlay.Background = HoverVeilBrush;
        ColorSwatch.Background = _swatchBrush;
        _loupeBitmap = new WriteableBitmap(LoupePatchSize, LoupePatchSize, 96, 96, PixelFormats.Bgra32, null);
        _loupeBuffer = new byte[LoupePatchSize * LoupePatchSize * 4];
        LoupeImage.Source = _loupeBitmap;

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;

        // Hide from Alt-Tab
        int exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, exStyle | NativeMethods.WS_EX_TOOLWINDOW);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Position across the entire virtual screen in exact physical pixels
        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            _snapshot.VirtualLeft,
            _snapshot.VirtualTop,
            _snapshot.Width,
            _snapshot.Height,
            NativeMethods.SWP_SHOWWINDOW);

        NativeMethods.SetForegroundWindow(hwnd);
        Activate();
        Focus();
        Keyboard.Focus(RootGrid);

        // Position hint banner centered on the primary monitor's top edge
        PositionHintBanner();

        if (NativeMethods.GetCursorPos(out var pt))
        {
            UpdatePointer(PhysicalToDip(pt.X - _snapshot.VirtualLeft, pt.Y - _snapshot.VirtualTop));
            RequestFrame();
        }
    }

    private void PositionHintBanner()
    {
        string action = _recording ? "record" : "capture";
        string tip = _recording ? $"  •  {CaptureShortcut.RecordLabel} to stop" : _mode.PickingWindow ? "" : "  •  C for hex";
        HintText.Text = _mode.PickingWindow
            ? $"Click a window to {action}  •  Space for region{tip}  •  Esc to cancel"
            : $"Drag to {action}  •  Space for window  •  Hold Space to move  •  Shift for square{tip}  •  Esc to cancel";
        HintBanner.MaxWidth = Math.Max(1, SystemParameters.PrimaryScreenWidth - 24);
        HintBanner.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        double bannerWidth = HintBanner.DesiredSize.Width;

        // Place near top-center of the primary screen (physical 0,0 to primary width)
        double primaryCenterPhysX = SystemParameters.PrimaryScreenWidth * GetScaleX() / 2.0;
        var primaryCenterDip = PhysicalToDip(primaryCenterPhysX - _snapshot.VirtualLeft, 24 - _snapshot.VirtualTop);

        double left = Math.Clamp(primaryCenterDip.X - bannerWidth / 2.0, 12, Math.Max(12, ActualWidth - bannerWidth - 12));
        double top = Math.Clamp(primaryCenterDip.Y, 14, Math.Max(14, ActualHeight - 50));

        Canvas.SetLeft(HintBanner, left);
        Canvas.SetTop(HintBanner, top);
    }

    private double GetScaleX() => ActualWidth > 0 ? _snapshot.Width / ActualWidth : 1.0;
    private double GetScaleY() => ActualHeight > 0 ? _snapshot.Height / ActualHeight : 1.0;

    private System.Windows.Point PhysicalToDip(double physX, double physY)
    {
        double sx = GetScaleX();
        double sy = GetScaleY();
        return new System.Windows.Point(physX / sx, physY / sy);
    }

    private (int Px, int Py) DipToPhysical(System.Windows.Point dip)
    {
        int px = (int)Math.Round(dip.X * GetScaleX());
        int py = (int)Math.Round(dip.Y * GetScaleY());
        return (Math.Clamp(px, 0, _snapshot.Width - 1), Math.Clamp(py, 0, _snapshot.Height - 1));
    }

    private void RootGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_mode.PickingWindow)
        {
            UpdatePointer(e.GetPosition(RootGrid));
            _pressedWindow = _hovered?.Window ?? 0;
            RequestFrame();
            return;
        }
        _dragStartDip = e.GetPosition(RootGrid);
        _currentDip = _dragStartDip;
        _isDragging = true;
        _selectionDip = new Rect(_dragStartDip, _dragStartDip);

        RootGrid.CaptureMouse();
        HintBanner.Opacity = 0.35;
        RequestFrame();
    }

    private void RootGrid_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        UpdatePointer(e.GetPosition(RootGrid));
        RequestFrame();
    }

    // Keep input current for Space, Enter and mouse-up even between rendered frames.
    private void UpdatePointer(System.Windows.Point pos)
    {
        if (_mode.PickingWindow)
        {
            var (x, y) = DipToPhysical(pos);
            var desktop = new System.Drawing.Rectangle(_snapshot.VirtualLeft, _snapshot.VirtualTop,
                _snapshot.Width, _snapshot.Height);
            _hovered = CaptureTarget.WindowAt(_windows, new System.Drawing.Point(x + desktop.X, y + desktop.Y), desktop);
            _selectionDip = _hovered is { Bounds: var bounds }
                ? new Rect(PhysicalToDip(bounds.Left - desktop.X, bounds.Top - desktop.Y),
                           PhysicalToDip(bounds.Right - desktop.X, bounds.Bottom - desktop.Y))
                : default;
        }
        else if (_isDragging)
        {
            if (pos != _currentDip) _mode.PointerMoved();
            if (_mode.Moving)
            {
                var delta = pos - _currentDip;
                double x = Math.Clamp(_selectionDip.X + delta.X, 0, Math.Max(0, ActualWidth - _selectionDip.Width));
                double y = Math.Clamp(_selectionDip.Y + delta.Y, 0, Math.Max(0, ActualHeight - _selectionDip.Height));
                _selectionDip = new Rect(x, y, _selectionDip.Width, _selectionDip.Height);
            }
            else
            {
                _selectionDip = ComputeSelectionRect(_dragStartDip, pos, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            }
        }
        _currentDip = pos;
    }

    private void RequestFrame()
    {
        if (_framePending) return;
        _framePending = true;
        CompositionTarget.Rendering += RenderFrame;
    }

    private void RenderFrame(object? sender, EventArgs e)
    {
        CompositionTarget.Rendering -= RenderFrame;
        _framePending = false;

        UpdateSelectionVisuals();
        if (!_isDragging && !_mode.PickingWindow)
            UpdateHoverVisuals(_currentDip);

        UpdateLoupe(_currentDip);
    }

    protected override void OnClosed(EventArgs e)
    {
        CompositionTarget.Rendering -= RenderFrame;
        base.OnClosed(e);
    }

    private void RootGrid_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_mode.PickingWindow)
        {
            UpdatePointer(e.GetPosition(RootGrid));
            if (_pressedWindow == _hovered?.Window)
            {
                CommitSelection();
                return;
            }
            _pressedWindow = 0;
            RequestFrame();
            return;
        }
        if (!_isDragging) return;
        var end = e.GetPosition(RootGrid);
        if (end != _currentDip)
            UpdatePointer(end);
        _isDragging = false;
        RootGrid.ReleaseMouseCapture();

        CommitSelection();
    }

    private void RootGrid_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        CancelCapture();
    }

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Fallback for input that didn't pass through the global hook.
        if (e.Key is Key.Escape or Key.Space)
        {
            if (!e.IsRepeat) HandleSelectionKey(e.Key == Key.Escape ? SelectionKey.Escape : SelectionKey.SpaceDown);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter && _selectionDip.Width >= 4 && _selectionDip.Height >= 4)
        {
            CommitSelection();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.C && !_isDragging && !_mode.PickingWindow)
        {
            try
            {
                var (px, py) = DipToPhysical(_currentDip);
                System.Windows.Clipboard.SetText(_snapshot.GetPixelHex(px, py));
                _hexCopiedUntil = DateTime.UtcNow.AddSeconds(1.2);
                RequestFrame();
            }
            catch { }
            e.Handled = true;
            return;
        }

        // Precision 1px (or 10px with Shift) cursor nudge with arrow keys
        int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
        int dx = 0, dy = 0;
        if (e.Key == Key.Left) dx = -step;
        else if (e.Key == Key.Right) dx = step;
        else if (e.Key == Key.Up) dy = -step;
        else if (e.Key == Key.Down) dy = step;

        if ((dx != 0 || dy != 0) && NativeMethods.GetCursorPos(out var pt))
        {
            NativeMethods.SetCursorPos(pt.X + dx, pt.Y + dy);
            e.Handled = true;
        }
    }

    private void Window_KeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Space) HandleSelectionKey(SelectionKey.SpaceUp);
    }

    internal void HandleSelectionKey(SelectionKey key)
    {
        if (key == SelectionKey.Escape)
        {
            CancelCapture();
        }
        else if (key == SelectionKey.SpaceDown)
        {
            _mode.PressSpace(_isDragging);
            if (!_isDragging) SwitchMode();
        }
        else if (_mode.Moving)
        {
            _mode.ReleaseSpace();
            if (_mode.PickingWindow)
            {
                SwitchMode();
                return;
            }
            // Re-anchor drag start to the opposite corner of current selection so continuing to resize feels seamless
            if (_isDragging)
            {
                double startX = Math.Abs(_currentDip.X - _selectionDip.Right) < Math.Abs(_currentDip.X - _selectionDip.Left)
                    ? _selectionDip.Left
                    : _selectionDip.Right;
                double startY = Math.Abs(_currentDip.Y - _selectionDip.Bottom) < Math.Abs(_currentDip.Y - _selectionDip.Top)
                    ? _selectionDip.Top
                    : _selectionDip.Bottom;
                _dragStartDip = new System.Windows.Point(startX, startY);
            }
        }
    }

    private void SwitchMode()
    {
        _isDragging = false;
        _pressedWindow = 0;
        RootGrid.ReleaseMouseCapture();
        _hovered = null;
        _selectionDip = default;
        Cursor = _mode.PickingWindow ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Cross;
        SelectionBorder.Background = _mode.PickingWindow ? WindowTint : null;
        HintBanner.Opacity = 1;
        PositionHintBanner();
        UpdatePointer(_currentDip);
        RequestFrame();
    }

    private Rect ComputeSelectionRect(System.Windows.Point start, System.Windows.Point end, bool lockSquare)
    {
        double dx = end.X - start.X;
        double dy = end.Y - start.Y;

        if (lockSquare)
        {
            double size = Math.Max(Math.Abs(dx), Math.Abs(dy));
            dx = dx < 0 ? -size : size;
            dy = dy < 0 ? -size : size;
        }

        double x1 = Math.Clamp(start.X, 0, ActualWidth);
        double y1 = Math.Clamp(start.Y, 0, ActualHeight);
        double x2 = Math.Clamp(start.X + dx, 0, ActualWidth);
        double y2 = Math.Clamp(start.Y + dy, 0, ActualHeight);

        double left = Math.Min(x1, x2);
        double top = Math.Min(y1, y2);
        double width = Math.Abs(x2 - x1);
        double height = Math.Abs(y2 - y1);
        return new Rect(left, top, width, height);
    }

    private void UpdateHoverVisuals(System.Windows.Point dip)
    {
        if (_settings.ShowGuidelines)
        {
            SetLine(CrosshairHShadow, 0, dip.Y, ActualWidth, dip.Y, true);
            SetLine(CrosshairH, 0, dip.Y, ActualWidth, dip.Y, true);
            SetLine(CrosshairVShadow, dip.X, 0, dip.X, ActualHeight, true);
            SetLine(CrosshairV, dip.X, 0, dip.X, ActualHeight, true);
        }
        else
        {
            CrosshairHShadow.Visibility = Visibility.Collapsed;
            CrosshairH.Visibility = Visibility.Collapsed;
            CrosshairVShadow.Visibility = Visibility.Collapsed;
            CrosshairV.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateSelectionVisuals()
    {
        if (!_isDragging && !_mode.PickingWindow && SelectionImage.Visibility != Visibility.Visible)
            return;

        CrosshairHShadow.Visibility = Visibility.Collapsed;
        CrosshairH.Visibility = Visibility.Collapsed;
        CrosshairVShadow.Visibility = Visibility.Collapsed;
        CrosshairV.Visibility = Visibility.Collapsed;

        double x = _selectionDip.X;
        double y = _selectionDip.Y;
        double w = _selectionDip.Width;
        double h = _selectionDip.Height;

        bool visible = w >= 1 && h >= 1;
        var vis = visible ? Visibility.Visible : Visibility.Collapsed;

        bool visibilityChanged = SelectionImage.Visibility != vis;
        if (visibilityChanged)
        {
            DimOverlay.Background = visible ? DragVeilBrush : HoverVeilBrush;
            SelectionImage.Visibility = vis;
            SelectionOuterBorder.Visibility = vis;
            SelectionBorder.Visibility = vis;
            DimensionsBadge.Visibility = vis;
        }

        SetBounds(SelectionOuterBorder, x - 1, y - 1, w + 2, h + 2);
        SetBounds(SelectionBorder, x, y, w, h);
        SetBounds(SelectionImage, x, y, w, h);

        // Corner handles
        bool showHandles = !_mode.PickingWindow && visible && w >= 16 && h >= 16;
        var hVis = showHandles ? Visibility.Visible : Visibility.Collapsed;
        HandleTL.Visibility = hVis;
        HandleTR.Visibility = hVis;
        HandleBL.Visibility = hVis;
        HandleBR.Visibility = hVis;
        if (showHandles)
        {
            Canvas.SetLeft(HandleTL, x - 3.5); Canvas.SetTop(HandleTL, y - 3.5);
            Canvas.SetLeft(HandleTR, x + w - 3.5); Canvas.SetTop(HandleTR, y - 3.5);
            Canvas.SetLeft(HandleBL, x - 3.5); Canvas.SetTop(HandleBL, y + h - 3.5);
            Canvas.SetLeft(HandleBR, x + w - 3.5); Canvas.SetTop(HandleBR, y + h - 3.5);
        }

        // Edge extension guidelines & subtle rule-of-thirds grid
        bool showGuides = !_mode.PickingWindow && visible && _settings.ShowGuidelines;
        SetLine(GuideLeft, x, 0, x, ActualHeight, showGuides);
        SetLine(GuideRight, x + w, 0, x + w, ActualHeight, showGuides);
        SetLine(GuideTop, 0, y, ActualWidth, y, showGuides);
        SetLine(GuideBottom, 0, y + h, ActualWidth, y + h, showGuides);

        bool showThirds = showGuides && w >= 72 && h >= 72;
        SetLine(ThirdsV1, x + w / 3.0, y, x + w / 3.0, y + h, showThirds);
        SetLine(ThirdsV2, x + 2.0 * w / 3.0, y, x + 2.0 * w / 3.0, y + h, showThirds);
        SetLine(ThirdsH1, x, y + h / 3.0, x + w, y + h / 3.0, showThirds);
        SetLine(ThirdsH2, x, y + 2.0 * h / 3.0, x + w, y + 2.0 * h / 3.0, showThirds);

        // Keep the reveal, dimensions and final crop on the same physical pixels.
        if (visible)
        {
            var physRect = SelectionToPhysicalRect();
            // The snapshot is 96 DPI, so absolute brush coordinates are source pixels.
            SelectionBrush.Viewbox = new Rect(physRect.X, physRect.Y, physRect.Width, physRect.Height);
            string dimensions = $"{physRect.Width} × {physRect.Height}";
            if (visibilityChanged || DimensionsText.Text != dimensions)
            {
                DimensionsText.Text = dimensions;
                DimensionsBadge.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            }

            double badgeW = DimensionsBadge.DesiredSize.Width;
            double badgeH = DimensionsBadge.DesiredSize.Height;
            double bx = Math.Clamp(x, 8, Math.Max(8, ActualWidth - badgeW - 8));
            double by = y - badgeH - 8;
            if (by < 8) by = y + h + 8;
            if (by + badgeH > ActualHeight - 8) by = y + 8;

            Canvas.SetLeft(DimensionsBadge, bx);
            Canvas.SetTop(DimensionsBadge, by);
        }
    }

    private static void SetBounds(FrameworkElement element, double x, double y, double width, double height)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
        element.Width = width;
        element.Height = height;
    }

    private void UpdateLoupe(System.Windows.Point dip)
    {
        if (_mode.PickingWindow || !_settings.ShowMagnifierLoupe)
        {
            LoupeCard.Visibility = Visibility.Collapsed;
            return;
        }

        LoupeCard.Visibility = Visibility.Visible;
        var (px, py) = DipToPhysical(dip);
        int half = LoupePatchSize / 2;

        int dstOffset = 0;
        for (int row = -half; row <= half; row++)
        {
            int sy = py + row;
            for (int col = -half; col <= half; col++)
            {
                int sx = px + col;
                if (sx >= 0 && sy >= 0 && sx < _snapshot.Width && sy < _snapshot.Height)
                {
                    int srcOffset = sy * _snapshot.Stride + sx * 4;
                    _loupeBuffer[dstOffset] = _snapshot.BgraPixels[srcOffset];
                    _loupeBuffer[dstOffset + 1] = _snapshot.BgraPixels[srcOffset + 1];
                    _loupeBuffer[dstOffset + 2] = _snapshot.BgraPixels[srcOffset + 2];
                    _loupeBuffer[dstOffset + 3] = 255;
                }
                else
                {
                    _loupeBuffer[dstOffset] = 24;
                    _loupeBuffer[dstOffset + 1] = 24;
                    _loupeBuffer[dstOffset + 2] = 27;
                    _loupeBuffer[dstOffset + 3] = 255;
                }
                dstOffset += 4;
            }
        }

        _loupeBitmap.WritePixels(
            new Int32Rect(0, 0, LoupePatchSize, LoupePatchSize),
            _loupeBuffer,
            LoupePatchSize * 4,
            0);

        var (r, g, b) = _snapshot.GetPixelRgb(px, py);
        _swatchBrush.Color = System.Windows.Media.Color.FromRgb(r, g, b);

        if (DateTime.UtcNow < _hexCopiedUntil)
            LoupePrimaryText.Text = $"Copied #{r:X2}{g:X2}{b:X2}";
        else if (_isDragging && SelectionImage.Visibility == Visibility.Visible)
            LoupePrimaryText.Text = $"{DimensionsText.Text} px";
        else
            LoupePrimaryText.Text = $"#{r:X2}{g:X2}{b:X2}";

        LoupeSecondaryText.Text = $"X:{px + _snapshot.VirtualLeft} Y:{py + _snapshot.VirtualTop}";

        // Position loupe card near cursor while keeping it safely inside the overlay bounds
        const double cardW = 160;
        const double cardH = 196;
        const double offset = 22;

        double lx = dip.X + offset;
        double ly = dip.Y + offset;

        if (lx + cardW > ActualWidth - 10)
            lx = dip.X - cardW - offset;
        if (ly + cardH > ActualHeight - 10)
            ly = dip.Y - cardH - offset;

        lx = Math.Clamp(lx, 10, Math.Max(10, ActualWidth - cardW - 10));
        ly = Math.Clamp(ly, 10, Math.Max(10, ActualHeight - cardH - 10));

        Canvas.SetLeft(LoupeCard, lx);
        Canvas.SetTop(LoupeCard, ly);
    }

    private Int32Rect SelectionToPhysicalRect()
    {
        double sx = GetScaleX();
        double sy = GetScaleY();

        int x = (int)Math.Round(_selectionDip.X * sx);
        int y = (int)Math.Round(_selectionDip.Y * sy);
        int w = Math.Max(1, (int)Math.Round(_selectionDip.Width * sx));
        int h = Math.Max(1, (int)Math.Round(_selectionDip.Height * sy));

        x = Math.Clamp(x, 0, _snapshot.Width - 1);
        y = Math.Clamp(y, 0, _snapshot.Height - 1);
        w = Math.Clamp(w, 1, _snapshot.Width - x);
        h = Math.Clamp(h, 1, _snapshot.Height - y);

        return new Int32Rect(x, y, w, h);
    }

    private void CommitSelection()
    {
        var physRect = SelectionToPhysicalRect();
        if (physRect.Width < 4 || physRect.Height < 4)
        {
            CancelCapture();
            return;
        }

        Result = _hovered ?? new CaptureTarget(new System.Drawing.Rectangle(
            physRect.X + _snapshot.VirtualLeft, physRect.Y + _snapshot.VirtualTop, physRect.Width, physRect.Height));
        DialogResult = true;
    }

    private void CancelCapture()
    {
        _isDragging = false;
        _pressedWindow = 0;
        RootGrid.ReleaseMouseCapture();
        Result = null;
        DialogResult = false;
    }

    private static void SetLine(System.Windows.Shapes.Line line, double x1, double y1, double x2, double y2, bool visible)
    {
        if (!visible)
        {
            line.Visibility = Visibility.Collapsed;
            return;
        }

        line.X1 = x1;
        line.Y1 = y1;
        line.X2 = x2;
        line.Y2 = y2;
        line.Visibility = Visibility.Visible;
    }
}
