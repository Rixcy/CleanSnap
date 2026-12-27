using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CleanSnap.Models;
using CleanSnap.Services;
using Cursors = System.Windows.Input.Cursors;
using Path = System.IO.Path;
using Point = System.Windows.Point;
using RadioButton = System.Windows.Controls.RadioButton;

namespace CleanSnap.Windows;

public partial class EditorWindow : Window
{
    private readonly CaptureResult? _capture;
    private readonly string _sourcePath;
    private int _formatIndex;
    private Point _anchor;
    private Shape? _stroke;
    private const double MaxZoom = 16;
    private double _zoom = 1;
    private Vector _pan;
    private Point? _panOrigin;
    private Cutout? _cutout;
    private int _previewFrame;
    private readonly List<EdgeStroke> _edges = [];
    private EdgeStroke? _edgeStroke;
    private bool Brushing => EraseTool.IsChecked == true || RestoreTool.IsChecked == true;
    private bool EditingEdges => Brushing || PanTool.IsChecked == true;
    private bool BrushReady => _cutout != null && (_capture != null || (_videoRemover != null && !_timer.IsEnabled));
    private CancellationTokenSource? _removing;
    private CancellationTokenSource? _measuring;
    private CancellationTokenSource? _saving;
    private bool _closeAfterSaving;
    private bool Transparent => RemoveBackground.IsChecked == true;

    public EditorWindow(CaptureResult capture, AppSettings settings)
    {
        InitializeComponent();
        _capture = capture;
        _sourcePath = capture.SavedFilePath ?? ScreenshotStorageService.NewCapturePath(settings, capture.CapturedAt, "png");
        _formatIndex = settings.ImageFormat == "JPEG" ? 1 : 0;
        Picture.Source = capture.Image;
        SetFrame(capture.PixelWidth, capture.PixelHeight);
        Loaded += (_, _) => MeasureFormats();
    }

    public EditorWindow(string recording)
    {
        InitializeComponent();
        Title = "CleanSnap · Edit recording";
        _sourcePath = recording;
        Formats.Visibility = Visibility.Collapsed;
        EdgeTitle.Visibility = Visibility.Collapsed;
        Playback.Visibility = Trim.Visibility = BrushScope.Visibility = Visibility.Visible;
        Toolbar.IsEnabled = Frame.IsEnabled = Playback.IsEnabled = Trim.IsEnabled = false;
        Status.Text = "Opening recording…";
        ShowFile(recording, "Show original");
        Loaded += OpenRecording;
    }

    private void SetFrame(int width, int height)
    {
        Frame.Width = width;
        Frame.Height = height;
        Dimensions.Text = $"{width} × {height} px";
        LayoutPreview();
    }

    private void Viewport_Changed(object sender, SizeChangedEventArgs e) => LayoutPreview();

    private void LayoutPreview(Vector anchor = default)
    {
        if (double.IsNaN(Frame.Width)) return; // Recording dimensions aren't known yet.
        double width = Viewport.ActualWidth, height = Viewport.ActualHeight;
        double scale = _zoom * Math.Min(width / Frame.Width, height / Frame.Height);
        if (scale <= 0) return;
        // Keep the pixel under the wheel pointer fixed. Buttons and resize use the center.
        if (Preview.Width > 0) _pan = anchor + (_pan - anchor) * (Frame.Width * scale / Preview.Width);
        Preview.Width = Frame.Width * scale;
        Preview.Height = Frame.Height * scale;
        RenderOptions.SetBitmapScalingMode(Preview, scale > 2 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        double dx = (width - Preview.Width) / 2, dy = (height - Preview.Height) / 2;
        _pan.X = dx < 0 ? Math.Clamp(_pan.X, dx, -dx) : 0;
        _pan.Y = dy < 0 ? Math.Clamp(_pan.Y, dy, -dy) : 0;
        Canvas.SetLeft(Preview, dx + _pan.X);
        Canvas.SetTop(Preview, dy + _pan.Y);
        if (Brushing && BrushReady && Viewport.IsMouseOver && _panOrigin == null)
            PositionBrush(Mouse.GetPosition(Viewport));
    }

    private void Zoom_Click(object sender, RoutedEventArgs e) =>
        SetZoom(sender == ZoomIn ? _zoom * 2 : sender == ZoomOut ? _zoom / 2 : 1);

    private void Viewport_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (_cutout == null || !EdgeTools.IsEnabled || Ink.IsMouseCaptured) return;
        var anchor = e.GetPosition(Viewport) - new Point(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2);
        SetZoom(_zoom * Math.Pow(2, e.Delta / 120.0), anchor);
        e.Handled = true;
    }

    private void SetZoom(double zoom, Vector anchor = default)
    {
        _zoom = Math.Clamp(zoom, 1, MaxZoom);
        if (_zoom == 1 && PanTool.IsChecked == true) EraseTool.IsChecked = true;
        ZoomLevel.Text = $"{_zoom:0.#}×";
        ZoomOut.IsEnabled = Fit.IsEnabled = PanTool.IsEnabled = _zoom > 1;
        ZoomIn.IsEnabled = _zoom < MaxZoom;
        LayoutPreview(anchor);
    }

    private void Background_Click(object sender, RoutedEventArgs e)
    {
        Pause();
        if (!Transparent)
        {
            _removing?.Cancel();
            _videoRemover?.Dispose();
            _videoRemover = null;
            SetCutout(null);
            return;
        }

        _measuring?.Cancel();
        Formats.IsEnabled = Undo.IsEnabled = Frame.IsEnabled = Playback.IsEnabled = Trim.IsEnabled = false;
        RefreshCutout();
    }

    private async void RefreshCutout()
    {
        // While a frame is in flight this request owns the session. Seeking and saving
        // can reuse it only after the preview has caught up with the playhead.
        var remover = _videoRemover;
        _videoRemover = null;
        BrushRing.Visibility = Visibility.Collapsed;
        if (EditingEdges) Undo.IsEnabled = false;
        Save.IsEnabled = false;
        Status.Text = _timer.IsEnabled ? SelectionStatus : "Removing background…";
        using var request = new CancellationTokenSource();
        _removing = request;
        try
        {
            remover ??= await Task.Run(() => new BackgroundRemover(), request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (_capture == null)
            {
                await PreviewCutoutAsync(remover, request.Token);
                request.Token.ThrowIfCancellationRequested();
                _videoRemover = remover;
                remover = null;
                UpdateUndo();
                Save.IsEnabled = true;
                return;
            }

            var result = await Task.Run(() => remover.Remove(_capture.Image), request.Token);
            request.Token.ThrowIfCancellationRequested();
            if (!result.HasSubject) throw new InvalidOperationException("No subject found. Try a closer capture.");
            SetCutout(result);
        }
        catch (Exception ex)
        {
            if (request.IsCancellationRequested) return;
            RemoveBackground.IsChecked = false;
            SetCutout(null);
            System.Windows.MessageBox.Show(this, ex.Message, "Could not remove background");
        }
        finally
        {
            remover?.Dispose();
            if (_removing == request) _removing = null;
        }
    }

    private void SetCutout(Cutout? cutout, int frame = 0)
    {
        bool changingFrame = _cutout != null && cutout != null;
        _cutout = cutout;
        _previewFrame = frame;
        Picture.Source = cutout?.Render(_edges, frame) ?? _capture?.Image;
        if (changingFrame) return;

        if (_player != null) _player.Visibility = cutout == null ? Visibility.Visible : Visibility.Hidden;
        EdgeTools.Visibility = cutout == null ? Visibility.Collapsed : Visibility.Visible;
        if (cutout != null) EraseTool.IsChecked = true;
        else if (EditingEdges) PenTool.IsChecked = true;
        SetZoom(1);
        Frame.IsEnabled = Playback.IsEnabled = Trim.IsEnabled = true;
        MarksChanged();
    }

    private void EdgeTool_Changed(object sender, RoutedEventArgs e)
    {
        BrushRing.Visibility = Visibility.Collapsed;
        Ink.Cursor = PanTool.IsChecked == true ? Cursors.SizeAll : Cursors.Cross;
        UpdateUndo();
    }

    private void TextTool_Changed(object sender, RoutedEventArgs e)
    {
        bool typing = TextTool.IsChecked == true;
        LabelInput.Visibility = typing ? Visibility.Visible : Visibility.Collapsed;
        Dimensions.Visibility = typing ? Visibility.Collapsed : Visibility.Visible;
        if (typing) { LabelInput.Focus(); LabelInput.SelectAll(); }
    }

    private void Ink_Down(object sender, MouseButtonEventArgs e)
    {
        Pause();
        Ink.Focus();
        if (PanTool.IsChecked == true || (_cutout != null && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)))
        {
            if (_zoom == 1 || !Ink.CaptureMouse()) return;
            BrushRing.Visibility = Visibility.Collapsed;
            Ink.Cursor = Cursors.SizeAll;
            _panOrigin = e.GetPosition(Viewport) - _pan;
            return;
        }
        _anchor = e.GetPosition(Ink);
        if (Brushing)
        {
            if (!BrushReady || !Ink.CaptureMouse()) return;
            _measuring?.Cancel();
            Save.IsEnabled = Undo.IsEnabled = false;
            int? frame = AllFrames.IsChecked == true ? null : _previewFrame;
            _edgeStroke = new EdgeStroke(RestoreTool.IsChecked == true, BrushSize.Value, frame, []);
            Ink_Move(sender, e);
            return;
        }
        var color = Colors.Children.OfType<RadioButton>().First(button => button.IsChecked == true).Background;
        double size = Math.Max(Frame.Width, Frame.Height);
        if (TextTool.IsChecked == true)
        {
            if (string.IsNullOrWhiteSpace(LabelInput.Text)) { LabelInput.Focus(); return; }
            double font = Math.Max(10, size / 32);
            var label = new TextBlock
            {
                Text = LabelInput.Text.Trim(), FontSize = font, FontWeight = FontWeights.SemiBold,
                Foreground = color, Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(205, 11, 17, 32)),
                Padding = new Thickness(font / 4, font / 10, font / 4, font / 10),
                TextWrapping = TextWrapping.Wrap, MaxWidth = Frame.Width, IsHitTestVisible = false
            };
            label.Measure(new System.Windows.Size(Frame.Width, double.PositiveInfinity));
            Canvas.SetLeft(label, Math.Max(0, Math.Min(_anchor.X, Frame.Width - label.DesiredSize.Width)));
            Canvas.SetTop(label, Math.Max(0, Math.Min(_anchor.Y, Frame.Height - label.DesiredSize.Height)));
            Ink.Children.Add(label);
            MarksChanged();
            return;
        }

        if (!Ink.CaptureMouse()) return;
        _stroke = CircleTool.IsChecked == true ? new Ellipse() : new Polyline
        {
            Points = { _anchor }, StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        _stroke.IsHitTestVisible = false;
        _stroke.Stroke = color;
        _stroke.StrokeThickness = Math.Max(2, size / 210);
        Ink.Children.Add(_stroke);
    }

    private void Ink_Move(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_panOrigin is Point origin)
        {
            _pan = e.GetPosition(Viewport) - origin;
            LayoutPreview();
            return;
        }
        Point point = e.GetPosition(Ink);
        if (Brushing && BrushReady)
        {
            PositionBrush(e.GetPosition(Viewport));
            if (_edgeStroke != null) _cutout!.Extend(_edgeStroke, point, (WriteableBitmap)Picture.Source);
            return;
        }
        if (_stroke == null) return;
        if (_stroke is Polyline line) line.Points.Add(point);
        else
        {
            var rect = new Rect(_anchor, point);
            Canvas.SetLeft(_stroke, rect.Left);
            Canvas.SetTop(_stroke, rect.Top);
            _stroke.Width = rect.Width;
            _stroke.Height = rect.Height;
        }
    }

    private void PositionBrush(Point pointer)
    {
        double diameter = BrushSize.Value * Preview.Width / Frame.Width + 3;
        BrushRing.Width = BrushRing.Height = diameter;
        Canvas.SetLeft(BrushRing, pointer.X - Canvas.GetLeft(Preview) - diameter / 2);
        Canvas.SetTop(BrushRing, pointer.Y - Canvas.GetTop(Preview) - diameter / 2);
        BrushRing.Visibility = Visibility.Visible;
    }

    private void Ink_Leave(object sender, System.Windows.Input.MouseEventArgs e) =>
        BrushRing.Visibility = Visibility.Collapsed;

    private void Ink_Up(object sender, MouseButtonEventArgs e)
    {
        Ink_Move(sender, e);
        Ink.ReleaseMouseCapture();
    }

    private void Ink_Released(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_panOrigin != null)
        {
            _panOrigin = null;
            if (PanTool.IsChecked != true) Ink.Cursor = Cursors.Cross;
            return;
        }
        if (_edgeStroke != null)
        {
            _edges.Add(_edgeStroke);
            _edgeStroke = null;
            MarksChanged();
            return;
        }
        if (_stroke == null) return;
        if (_stroke is Ellipse && !(_stroke.Width > 0 && _stroke.Height > 0))
            Ink.Children.Remove(_stroke);
        _stroke = null;
        MarksChanged();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (EditingEdges)
        {
            _edges.RemoveAt(_edges.FindLastIndex(s => s.AppliesTo(_previewFrame)));
            Picture.Source = _cutout!.Render(_edges, _previewFrame);
        }
        else Ink.Children.RemoveAt(Ink.Children.Count - 1);
        MarksChanged();
    }

    private void UpdateUndo()
    {
        Undo.IsEnabled = EditingEdges ? BrushReady && _edges.Any(s => s.AppliesTo(_previewFrame)) : Ink.Children.Count > 0;
        Undo.ToolTip = EditingEdges ? "Undo last brush stroke visible here (Ctrl+Z)" : "Undo last mark (Ctrl+Z)";
    }

    private void MarksChanged()
    {
        UpdateUndo();
        if (_capture != null) MeasureFormats();
        else UpdateRange();
    }

    // Frame includes the source image. Ink alone is transparent anywhere the video should show through.
    private CaptureResult Render(FrameworkElement layer)
    {
        Frame.UpdateLayout();
        int width = (int)Frame.Width, height = (int)Frame.Height;
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(layer);
        bitmap.Freeze();
        return new CaptureResult { Image = bitmap, PixelWidth = width, PixelHeight = height };
    }

    private async void MeasureFormats()
    {
        _measuring?.Cancel();
        using var request = new CancellationTokenSource();
        _measuring = request;
        Save.IsEnabled = Formats.IsEnabled = false;
        Status.Text = "Measuring file sizes…";
        try
        {
            // Coalesce rapid strokes. Never offer bytes from a previous revision of the image.
            if (Ink.Children.Count > 0 || _edges.Count > 0) await Task.Delay(200, request.Token);
            bool transparent = Transparent;
            var image = Ink.Children.Count == 0 && !transparent ? _capture! : Render(Frame);
            var options = await Task.Run(() => ImageExport.Encode(image, request.Token, transparent), request.Token);
            request.Token.ThrowIfCancellationRequested();
            Formats.ItemsSource = options;
            Formats.SelectedIndex = transparent ? 0 : _formatIndex;
            Save.IsEnabled = Formats.IsEnabled = true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!request.IsCancellationRequested) Status.Text = $"Could not encode image: {ex.Message}";
        }
        finally
        {
            if (_measuring == request) _measuring = null;
        }
    }

    private void Formats_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Formats.SelectedItem is not ImageExport option)
        {
            // Ctrl+click can clear even a single-selection ListBox.
            if (Formats.IsEnabled && Formats.Items.Count > 0) Formats.SelectedIndex = Transparent ? 0 : _formatIndex;
            return;
        }
        if (!Transparent) _formatIndex = Formats.SelectedIndex;
        Status.Text = $"{option.Format}  ·  {option.Bytes.Length:N0} bytes  ·  Original stays unchanged";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        Pause();
        var image = Formats.SelectedItem as ImageExport;
        if (image == null && _clip == null) return;
        string ext = image?.Extension ?? (_videoRemover != null ? "mov" : "mp4");
        string format = image?.Format ?? (_videoRemover != null ? "Transparent MOV" : "MP4");
        string folder = Path.GetDirectoryName(_sourcePath)!;
        string name = $"{Path.GetFileNameWithoutExtension(_sourcePath)} - edited";
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save a copy", InitialDirectory = folder,
            FileName = Path.GetFileName(ScreenshotStorageService.NewPath(folder, name, ext)),
            Filter = $"{format} (*.{ext})|*.{ext}", DefaultExt = ext, OverwritePrompt = false
        };
        dialog.FileOk += (_, args) =>
        {
            string actual = Path.GetExtension(dialog.FileName).ToLowerInvariant();
            if (actual != "." + ext && !(ext == "jpg" && actual == ".jpeg"))
                Status.Text = $"Choose a .{ext} file name.";
            else if (File.Exists(dialog.FileName))
                Status.Text = "Choose a new name to keep the existing file.";
            else return;
            args.Cancel = true;
            System.Windows.MessageBox.Show(this, Status.Text, "Save a copy");
        };
        if (dialog.ShowDialog(this) != true) return;

        using var save = new CancellationTokenSource();
        _saving = save;
        EdgeTools.IsEnabled = Toolbar.IsEnabled = Frame.IsEnabled = Formats.IsEnabled = Playback.IsEnabled = Trim.IsEnabled = Save.IsEnabled = false;
        Status.Text = "Saving a copy…";
        try
        {
            if (image != null)
                await EditorExport.SaveImageAsync(image, dialog.FileName, save.Token);
            else
            {
                CancelSave.Visibility = Visibility.Visible;
                var marks = Ink.Children.Count == 0 ? null : Render(Ink);
                var progress = new Progress<double>(value =>
                {
                    if (_saving == save && !save.IsCancellationRequested) Status.Text = $"Saving {format}… {value:0}%";
                });
                await EditorExport.SaveClipAsync(_clip!, _range, marks, _videoRemover, _edges, dialog.FileName, save.Token, progress);
            }
            Status.Text = $"Saved {Path.GetFileName(dialog.FileName)}";
            ShowFile(dialog.FileName, "Show copy in Explorer");
        }
        catch (OperationCanceledException) when (save.IsCancellationRequested) { Status.Text = "Export cancelled."; }
        catch (Exception ex)
        {
            Status.Text = "Save failed. The original is unchanged.";
            System.Windows.MessageBox.Show(this, ex.Message, "Could not save a copy");
        }
        finally
        {
            _saving = null;
            CancelSave.Visibility = Visibility.Collapsed;
            EdgeTools.IsEnabled = Toolbar.IsEnabled = Frame.IsEnabled = Formats.IsEnabled = Playback.IsEnabled = Trim.IsEnabled = Save.IsEnabled = true;
            if (_closeAfterSaving) Close();
        }
    }

    private void CancelSave_Click(object sender, RoutedEventArgs e)
    {
        _saving?.Cancel();
        Status.Text = "Cancelling export…";
    }

    private void ShowFile(string path, string label)
    {
        Reveal.Content = label;
        Reveal.ToolTip = path;
        Reveal.Visibility = Visibility.Visible;
    }

    private void Reveal_Click(object sender, RoutedEventArgs e) =>
        ScreenshotStorageService.ShowInExplorer((string)Reveal.ToolTip);

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_saving != null || Ink.IsMouseCaptured || e.IsRepeat) return;
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && Save.IsEnabled) Save_Click(sender, e);
        else if (LabelInput.IsKeyboardFocused) return;
        else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control && Undo.IsEnabled) Undo_Click(sender, e);
        else if (_cutout != null && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (e.Key is Key.OemPlus or Key.Add) SetZoom(_zoom * 2);
            else if (e.Key is Key.OemMinus or Key.Subtract) SetZoom(_zoom / 2);
            else if (e.Key is Key.D0 or Key.NumPad0) SetZoom(1);
            else return;
        }
        else if (e.Key == Key.Space && _clip != null && Playback.IsEnabled && !BrushScope.IsKeyboardFocusWithin) Play_Click(sender, e);
        else return;
        e.Handled = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_saving != null)
        {
            e.Cancel = true;
            _closeAfterSaving = true;
            _saving.Cancel();
            Status.Text = "Cancelling export…";
        }
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _removing?.Cancel();
        _videoRemover?.Dispose();
        _measuring?.Cancel();
        _timer.Stop();
        _player?.Close();
        base.OnClosed(e);
    }
}
