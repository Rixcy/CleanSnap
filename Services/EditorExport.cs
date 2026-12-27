using System.IO;
using System.Windows.Media.Imaging;
using CleanSnap.Models;
using Windows.Foundation;
using Windows.Media.Editing;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace CleanSnap.Services;

internal static class EditorExport
{
    public static Task SaveImageAsync(ImageExport image, string path, CancellationToken token) =>
        WriteCopyAsync(path, token, temp => File.WriteAllBytesAsync(temp, image.Bytes, token));

    public static Task SaveClipAsync(MediaClip original, ClipRange range, CaptureResult? marks,
        BackgroundRemover? remover, IReadOnlyList<EdgeStroke> strokes, string path, CancellationToken token,
        IProgress<double>? progress = null) =>
        WriteCopyAsync(path, token, async temp =>
        {
            if (!range.IsValid(original.OriginalDuration))
                throw new ArgumentException("Keep at least one frame of the recording.");

            // Cutout preview and export sample the same frames on the original timeline.
            var clip = original.Clone();
            if (remover == null)
            {
                clip.TrimTimeFromStart = range.Start;
                clip.TrimTimeFromEnd = original.OriginalDuration - range.End;
            }
            var source = clip.GetVideoEncodingProperties();
            var composition = new MediaComposition();
            composition.Clips.Add(clip);

            if (remover != null)
            {
                // MP4/H.264 has no alpha. Segment every source frame before adding the ink.
                var (first, frames) = range.SourceFrames(original.OriginalDuration);
                await Task.Run(async () =>
                {
                    int width = (int)source.Width, height = (int)source.Height;
                    byte[]? ink = null;
                    if (marks != null)
                    {
                        ink = new byte[checked(width * height * 4)];
                        marks.Image.CopyPixels(ink, width * 4, 0);
                    }
                    using var stream = File.OpenWrite(temp);
                    var movie = new PngMovie(stream);
                    bool hasSubject = false;
                    for (int i = 0; i < frames; i++)
                    {
                        int index = first + i;
                        var frame = await ReadFrameAsync(composition, index, token);
                        var result = remover.Remove(frame);
                        hasSubject |= result.HasSubject || strokes.Any(s => s.Restore && s.AppliesTo(index));
                        token.ThrowIfCancellationRequested();
                        movie.AddFrame(new CaptureResult { Image = result.Render(strokes, index, ink) }.Png);
                        progress?.Report(100.0 * (i + 1) / frames);
                    }
                    if (!hasSubject) throw new InvalidOperationException("No subject found in the selection. Try a closer capture.");
                    movie.Finish(width, height);
                }, token);
                return;
            }

            string? overlay = null;
            try
            {
                if (marks != null)
                {
                    overlay = Path.Combine(Path.GetTempPath(), $"CleanSnap-{Guid.NewGuid():N}.png");
                    var pixels = await Task.Run(() => marks.Png, token);
                    await File.WriteAllBytesAsync(overlay, pixels, token);
                    var png = await StorageFile.GetFileFromPathAsync(overlay);
                    var ink = await MediaClip.CreateFromImageFileAsync(png, clip.TrimmedDuration);
                    var frame = new Rect(0, 0, source.Width, source.Height);
                    var layer = new MediaOverlayLayer();
                    layer.Overlays.Add(new MediaOverlay(ink, frame, 1));
                    composition.OverlayLayers.Add(layer);
                }

                var output = await StorageFile.GetFileFromPathAsync(temp);
                var profile = VideoRecorder.CreateProfile(source.Width, source.Height);
                var result = await composition.RenderToFileAsync(output, MediaTrimmingPreference.Precise, profile)
                    .AsTask(token, progress);
                if (result != TranscodeFailureReason.None)
                    throw new InvalidOperationException($"Windows could not export the clip ({result}).");
            }
            finally
            {
                ScreenshotStorageService.TryDeleteFile(overlay);
            }
        });

    internal static async Task<BitmapSource> ReadFrameAsync(MediaComposition composition, int index, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var size = composition.Clips[0].GetVideoEncodingProperties();
        int width = (int)size.Width, height = (int)size.Height;
        var position = TimeSpan.FromSeconds((double)index / RecordingLayout.FramesPerSecond);
        using var frame = await composition.GetThumbnailAsync(position, width, height, VideoFramePrecision.NearestFrame).AsTask(token);
        using var stream = frame.AsStreamForRead();
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        if (image.PixelWidth != width || image.PixelHeight != height)
            throw new InvalidOperationException("Windows could not read the full recording frame.");
        return image;
    }

    // Stage beside the destination. A cancellation, codec error or name collision never
    // leaves a partial export at the chosen path or replaces the original capture.
    private static async Task WriteCopyAsync(string path, CancellationToken token, Func<string, Task> write)
    {
        token.ThrowIfCancellationRequested();
        if (File.Exists(path)) throw new IOException("Choose a new name to keep the existing file.");
        string temp = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}{Path.GetExtension(path)}");
        File.Open(temp, FileMode.CreateNew, FileAccess.Write).Dispose();
        try
        {
            await write(temp);
            token.ThrowIfCancellationRequested();
            if (new FileInfo(temp).Length == 0) throw new IOException("The export was empty.");
            File.Move(temp, path);
        }
        finally
        {
            ScreenshotStorageService.TryDeleteFile(temp);
        }
    }
}
