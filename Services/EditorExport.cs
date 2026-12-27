using System.IO;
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
        string path, CancellationToken token, IProgress<double>? progress = null) =>
        WriteCopyAsync(path, token, async temp =>
        {
            if (!range.IsValid(original.OriginalDuration))
                throw new ArgumentException("Keep at least one frame of the recording.");

            // Every export starts from the untrimmed clip, including after a cancelled save.
            var clip = original.Clone();
            clip.TrimTimeFromStart = range.Start;
            clip.TrimTimeFromEnd = original.OriginalDuration - range.End;
            var source = clip.GetVideoEncodingProperties();
            var composition = new MediaComposition();
            composition.Clips.Add(clip);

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
