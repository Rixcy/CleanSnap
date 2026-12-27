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
    private CancellationTokenSource? _measuring;
    private CancellationTokenSource? _saving;
    private bool _closeAfterSaving;

    public EditorWindow(CaptureResult capture, AppSettings settings)
    {
        InitializeComponent();
        _capture = capture;
        _sourcePath = capture.SavedFilePath ?? ScreenshotStorageService.NewCapturePath(settings, capture.CapturedAt, "png");
        _formatIndex = settings.ImageFormat == "JPEG" ? 1 : 0;
        SetFrame(new System.Windows.Controls.Image { Source = capture.Image, Stretch = Stretch.Fill },
            capture.PixelWidth, capture.PixelHeight);
        Loaded += (_, _) => MeasureFormats();
    }

    public EditorWindow(string recording)
    {
        InitializeComponent();
        Title = "CleanSnap · Edit recording";
        _sourcePath = recording;
        Formats.Visibility = Visibility.Collapsed;
        Playback.Visibility = Trim.Visibility = Visibility.Visible;
        Toolbar.IsEnabled = Frame.IsEnabled = Playback.IsEnabled = Trim.IsEnabled = false;
        Status.Text = "Opening recording…";
        ShowFile(recording, "Show original");
        Loaded += OpenRecording;
    }

    private void SetFrame(FrameworkElement media, int width, int height)
    {
        Frame.Width = width;
        Frame.Height = height;
        Frame.Children.Insert(0, media);
        Dimensions.Text = $"{width} × {height} px";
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
        _anchor = e.GetPosition(Ink);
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
        if (_stroke == null) return;
        Point point = e.GetPosition(Ink);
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

    private void Ink_Up(object sender, MouseButtonEventArgs e)
    {
        Ink_Move(sender, e);
        Ink.ReleaseMouseCapture();
    }

    private void Ink_Released(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_stroke == null) return;
        if (_stroke is Ellipse && !(_stroke.Width > 0 && _stroke.Height > 0))
            Ink.Children.Remove(_stroke);
        _stroke = null;
        MarksChanged();
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        Ink.Children.RemoveAt(Ink.Children.Count - 1);
        MarksChanged();
    }

    private void MarksChanged()
    {
        Undo.IsEnabled = Ink.Children.Count > 0;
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
            if (Ink.Children.Count > 0) await Task.Delay(200, request.Token);
            var image = Ink.Children.Count == 0 ? _capture! : Render(Frame);
            var options = await Task.Run(() => ImageExport.Encode(image, request.Token), request.Token);
            request.Token.ThrowIfCancellationRequested();
            Formats.ItemsSource = options;
            Formats.SelectedIndex = _formatIndex;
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
            if (Formats.IsEnabled && Formats.Items.Count > 0) Formats.SelectedIndex = _formatIndex;
            return;
        }
        _formatIndex = Formats.SelectedIndex;
        Status.Text = $"{option.Format}  ·  {option.Bytes.Length:N0} bytes  ·  Original stays unchanged";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        Pause();
        var image = Formats.SelectedItem as ImageExport;
        if (image == null && _clip == null) return;
        string ext = image?.Extension ?? "mp4";
        string folder = Path.GetDirectoryName(_sourcePath)!;
        string name = $"{Path.GetFileNameWithoutExtension(_sourcePath)} - edited";
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save a copy", InitialDirectory = folder,
            FileName = Path.GetFileName(ScreenshotStorageService.NewPath(folder, name, ext)),
            Filter = $"{image?.Format ?? "MP4"} (*.{ext})|*.{ext}", DefaultExt = ext, OverwritePrompt = false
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
        Toolbar.IsEnabled = Frame.IsEnabled = Formats.IsEnabled = Playback.IsEnabled = Trim.IsEnabled = Save.IsEnabled = false;
        Status.Text = "Saving a copy…";
        try
        {
            if (image != null)
                await EditorExport.SaveImageAsync(image, dialog.FileName, save.Token);
            else
            {
                var marks = Ink.Children.Count == 0 ? null : Render(Ink);
                var progress = new Progress<double>(value =>
                {
                    if (_saving == save) Status.Text = $"Saving clip… {value:0}%";
                });
                await EditorExport.SaveClipAsync(_clip!, _range, marks, dialog.FileName, save.Token, progress);
            }
            Status.Text = $"Saved {Path.GetFileName(dialog.FileName)}";
            ShowFile(dialog.FileName, "Show copy in Explorer");
        }
        catch (OperationCanceledException) when (save.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Status.Text = "Save failed. The original is unchanged.";
            System.Windows.MessageBox.Show(this, ex.Message, "Could not save a copy");
        }
        finally
        {
            _saving = null;
            Toolbar.IsEnabled = Frame.IsEnabled = Formats.IsEnabled = Playback.IsEnabled = Trim.IsEnabled = Save.IsEnabled = true;
            if (_closeAfterSaving) Close();
        }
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
        if (_saving != null || _stroke != null || e.IsRepeat) return;
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control && Save.IsEnabled) Save_Click(sender, e);
        else if (LabelInput.IsKeyboardFocused) return;
        else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control && Undo.IsEnabled) Undo_Click(sender, e);
        else if (e.Key == Key.Space && _clip != null && Playback.IsEnabled) Play_Click(sender, e);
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
        _measuring?.Cancel();
        _timer.Stop();
        _player?.Close();
        base.OnClosed(e);
    }
}
