using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CleanSnap.Models;
using CleanSnap.Services;
using Windows.Media.Editing;
using Windows.Storage;

namespace CleanSnap.Windows;

public partial class EditorWindow
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private MediaElement? _player;
    private MediaClip? _clip;
    private ClipRange _range;
    private BackgroundRemover? _videoRemover;
    private bool _followingPlayer;
    private TimeSpan Playhead => TimeSpan.FromTicks((long)Timeline.Value);
    private int CurrentFrame => _range.FrameAt(Playhead, _clip!.OriginalDuration);

    private async void OpenRecording(object sender, RoutedEventArgs e)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(_sourcePath);
            _clip = await MediaClip.CreateFromFileAsync(file);
            if (!IsLoaded) return;
            var video = _clip.GetVideoEncodingProperties();
            if (_clip.OriginalDuration <= TimeSpan.Zero || video.Width == 0 || video.Height == 0)
                throw new InvalidOperationException("The recording contains no playable frames.");

            // Use the same duration and pixel grid as the exporter, even for padded regions.
            Timeline.Maximum = _clip.OriginalDuration.Ticks;
            Timeline.SmallChange = RecordingLayout.FrameInterval.Ticks;
            Timeline.LargeChange = TimeSpan.TicksPerSecond;
            _range = new ClipRange(TimeSpan.Zero, _clip.OriginalDuration);
            _player = new MediaElement
            {
                LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close,
                Stretch = Stretch.Fill, ScrubbingEnabled = true
            };
            _player.MediaOpened += (_, _) =>
            {
                Toolbar.IsEnabled = Frame.IsEnabled = Playback.IsEnabled = Trim.IsEnabled = true;
                UpdateRange();
            };
            _player.MediaFailed += (_, args) => PlaybackFailed(args.ErrorException);
            _player.MediaEnded += (_, _) => FinishPlayback();
            _timer.Tick += (_, _) =>
            {
                var position = _player.Position;
                if (position >= _range.End) { FinishPlayback(); return; }
                _followingPlayer = true;
                Timeline.Value = position.Ticks;
                _followingPlayer = false;
            };
            Frame.Children.Insert(0, _player);
            SetFrame((int)video.Width, (int)video.Height);
            _player.Source = new Uri(_sourcePath);
            _player.Pause();
        }
        catch (Exception ex) { PlaybackFailed(ex); }
    }

    private async Task PreviewCutoutAsync(BackgroundRemover remover, CancellationToken token)
    {
        var source = new MediaComposition();
        source.Clips.Add(_clip!.Clone());
        while (true)
        {
            // Keep at most one frame in flight. Playback can skip ahead; a paused seek
            // must never display an old result in place of the requested frame.
            int index = CurrentFrame;
            var result = await Task.Run(async () =>
            {
                var frame = await EditorExport.ReadFrameAsync(source, index, token);
                return remover.Remove(frame);
            }, token);
            token.ThrowIfCancellationRequested();
            if (index != CurrentFrame && !_timer.IsEnabled) continue;
            SetCutout(result, index);
            if (index != CurrentFrame) continue;

            Status.Text = result.HasSubject ? SelectionStatus : "No subject detected here. Brush with Restore or choose another frame.";
            return;
        }
    }

    private void PlaybackFailed(Exception error)
    {
        _removing?.Cancel();
        _timer.Stop();
        Toolbar.IsEnabled = Frame.IsEnabled = Playback.IsEnabled = Trim.IsEnabled = Save.IsEnabled = false;
        Status.Text = $"Recording saved. Could not open the preview: {error.Message}";
        Status.ToolTip = Status.Text;
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_timer.IsEnabled) { Pause(); return; }
        // A slider position can include a fractional tick. Rounding it back onto the
        // slider would start a second cutout of the very frame we're resuming from.
        var start = _range.PlayFrom(Playhead);
        if (start != Playhead) Timeline.Value = start.Ticks;
        _player!.Play();
        Play.Content = "Pause";
        _timer.Start();
        UpdateUndo();
        BrushRing.Visibility = Visibility.Collapsed;
        if (Transparent) Status.Text = SelectionStatus;
    }

    private void Pause()
    {
        if (!_timer.IsEnabled) return;
        _timer.Stop();
        _player!.Pause();
        Play.Content = "Play";
        UpdateUndo();
        if (_removing != null) Status.Text = "Updating preview…";
    }

    private void FinishPlayback()
    {
        Pause();
        Timeline.Value = _range.End.Ticks;
    }

    private void Timeline_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_player == null) return;
        if (!_followingPlayer)
        {
            Pause();
            _player.Position = Playhead;
        }
        UpdatePlayhead();
    }

    private void SetStart_Click(object sender, RoutedEventArgs e)
    {
        _range = _range with { Start = Playhead };
        UpdateRange();
    }

    private void SetEnd_Click(object sender, RoutedEventArgs e)
    {
        _range = _range with { End = Playhead };
        UpdateRange();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _range = new ClipRange(TimeSpan.Zero, _clip!.OriginalDuration);
        UpdateRange();
    }

    private void UpdateRange()
    {
        Pause();
        Timeline.SelectionStart = _range.Start.Ticks;
        Timeline.SelectionEnd = _range.End.Ticks;
        SetStart.Content = $"Set start   {Time(_range.Start)}";
        SetEnd.Content = $"Set end   {Time(_range.End)}";
        Reset.IsEnabled = _range.Length != _clip!.OriginalDuration;
        Save.IsEnabled = Transparent ? _videoRemover != null : Reset.IsEnabled || Ink.Children.Count > 0;
        Status.Text = SelectionStatus;
        UpdatePlayhead();
    }

    private string SelectionStatus => $"{Time(_range.Length)} selected  ·  " + (Transparent
        ? "Transparent MOV  ·  Preview may skip frames" : "Marks stay on the entire clip");

    private void UpdatePlayhead()
    {
        if (_videoRemover != null && _previewFrame != CurrentFrame) RefreshCutout();
        var duration = _clip!.OriginalDuration;
        Clock.Text = $"{Time(Playhead)} / {Time(duration)}";
        SetStart.IsEnabled = (_range with { Start = Playhead }).IsValid(duration);
        SetEnd.IsEnabled = (_range with { End = Playhead }).IsValid(duration);
    }

    private static string Time(TimeSpan value) => $"{(int)value.TotalMinutes:00}:{value:ss\\.ff}";
}
