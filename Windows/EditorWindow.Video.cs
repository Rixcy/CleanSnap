using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CleanSnap.Models;
using Windows.Media.Editing;
using Windows.Storage;

namespace CleanSnap.Windows;

public partial class EditorWindow
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private MediaElement? _player;
    private MediaClip? _clip;
    private ClipRange _range;
    private bool _followingPlayer;
    private TimeSpan Playhead => TimeSpan.FromTicks((long)Timeline.Value);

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
            SetFrame(_player, (int)video.Width, (int)video.Height);
            _player.Source = new Uri(_sourcePath);
            _player.Pause();
        }
        catch (Exception ex) { PlaybackFailed(ex); }
    }

    private void PlaybackFailed(Exception error)
    {
        _timer.Stop();
        Toolbar.IsEnabled = Frame.IsEnabled = Playback.IsEnabled = Trim.IsEnabled = Save.IsEnabled = false;
        Status.Text = $"Recording saved. Could not open the preview: {error.Message}";
        Status.ToolTip = Status.Text;
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_timer.IsEnabled) { Pause(); return; }
        Timeline.Value = _range.PlayFrom(Playhead).Ticks;
        _player!.Play();
        Play.Content = "Pause";
        _timer.Start();
    }

    private void Pause()
    {
        if (!_timer.IsEnabled) return;
        _timer.Stop();
        _player!.Pause();
        Play.Content = "Play";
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
        Save.IsEnabled = Reset.IsEnabled || Ink.Children.Count > 0;
        Status.Text = $"{Time(_range.Length)} selected  ·  Marks stay on the entire clip";
        UpdatePlayhead();
    }

    private void UpdatePlayhead()
    {
        var duration = _clip!.OriginalDuration;
        Clock.Text = $"{Time(Playhead)} / {Time(duration)}";
        SetStart.IsEnabled = (_range with { Start = Playhead }).IsValid(duration);
        SetEnd.IsEnabled = (_range with { End = Playhead }).IsValid(duration);
    }

    private static string Time(TimeSpan value) => $"{(int)value.TotalMinutes:00}:{value:ss\\.ff}";
}
