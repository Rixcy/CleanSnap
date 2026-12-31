using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using CleanSnap.Models;
using static CleanSnap.Models.RecordingLayout;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;

namespace CleanSnap.Services;

internal static class VideoRecorder
{
    public static async Task<bool> RecordAsync(CaptureTarget target, string path, bool shadow, CancellationToken stop)
    {
        using var window = target.Window == 0 ? null : new WindowCapture(target.Window, recording: true, shadow);
        using var region = window == null ? new RegionFrame(target.Bounds) : null;
        var layout = new RecordingLayout(window?.Size ?? target.Bounds.Size);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.mp4");
        var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        bool finalized = false;
        try
        {
            using (file)
            {
                if (!await EncodeAsync(file, layout, ReadFrame, stop)) return false;
            }
            finalized = true;
            try
            {
                File.Move(temporary, path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"Could not rename the recording. Your video is saved at {temporary}", ex);
            }
        }
        finally
        {
            if (!finalized) ScreenshotStorageService.TryDeleteFile(temporary);
        }

        Task<byte[]?> ReadFrame(CancellationToken token) => window != null
            ? window.ReadAsync(token)
            : Task.FromResult<byte[]?>(region!.Capture(includeCursor: true));
    }

    internal static MediaEncodingProfile CreateProfile(uint width, uint height)
    {
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        profile.Audio = null;
        profile.Video.Width = width;
        profile.Video.Height = height;
        profile.Video.Bitrate = (uint)Math.Clamp((long)width * height * 4, 500_000, 40_000_000);
        profile.Video.FrameRate.Numerator = FramesPerSecond;
        profile.Video.FrameRate.Denominator = 1;
        return profile;
    }

    internal static async Task<bool> EncodeAsync(Stream file, RecordingLayout layout,
        Func<CancellationToken, Task<byte[]?>> readFrame, CancellationToken stop)
    {
        uint width = (uint)layout.Width, height = (uint)layout.Height;
        var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, width, height);
        input.FrameRate.Numerator = FramesPerSecond;
        input.FrameRate.Denominator = 1;
        var source = new MediaStreamSource(new VideoStreamDescriptor(input)) { BufferTime = TimeSpan.Zero };
        var profile = CreateProfile(width, height);

        var clock = new Stopwatch();
        var nextFrame = TimeSpan.Zero;
        Exception? failure = null;
        source.Starting += (_, args) => args.Request.SetActualStartPosition(TimeSpan.Zero);
        source.SampleRequested += SupplyFrame;
        using var output = file.AsRandomAccessStream();
        try
        {
            var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
            var conversion = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, output, profile);
            if (!conversion.CanTranscode)
                throw new InvalidOperationException($"Windows cannot encode this MP4 ({conversion.FailureReason}). Try a smaller region or check media support.");

            await conversion.TranscodeAsync();
            if (failure != null) throw failure;
            if (!clock.IsRunning && !stop.IsCancellationRequested)
                throw new InvalidOperationException("No frames received. Check that the selected window is still available.");
            return clock.IsRunning;
        }
        finally
        {
            source.SampleRequested -= SupplyFrame;
        }

        async void SupplyFrame(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs args)
        {
            var request = args.Request;
            var deferral = request.GetDeferral();
            MediaStreamSample? sample = null;
            try
            {
                var wait = nextFrame - clock.Elapsed;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, stop);
                if (stop.IsCancellationRequested) return;

                var timestamp = clock.Elapsed;
                var pixels = await readFrame(stop);
                if (pixels == null || stop.IsCancellationRequested) return;
                if (!clock.IsRunning) clock.Start();
                nextFrame = timestamp + FrameInterval;
                sample = MediaStreamSample.CreateFromBuffer(layout.Pad(pixels).AsBuffer(), timestamp);
                sample.Duration = FrameInterval;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                // Completing a request without a sample ends the stream and lets Windows finalize the MP4.
                try { request.Sample = sample; }
                catch (Exception ex) { failure ??= ex; }
                finally { deferral.Complete(); }
            }
        }
    }
}
