using System.IO;
using System.Windows;
using Windows.Media.Editing;
using Windows.Storage;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CleanSnap.Models;
using CleanSnap.Services;

// Run on Windows with: dotnet run --project Tests/CaptureTests.csproj
if (args is ["--deskflow"])
{
    DeskflowClipboardTests.Run();
    return;
}

if (args is ["--window"])
{
    await WindowCaptureTests.RunAsync();
    return;
}

if (args is ["--editor"])
{
    await VerifyRecordingAsync();
    return;
}

// Pure black and white outside the selection must not influence its levels.
byte[] pixels = [
    0, 0, 0, 255,
    6, 15, 25, 255,
    116, 125, 135, 255,
    226, 235, 245, 255,
    255, 255, 255, 255
];
var snapshot = new VirtualScreenSnapshot
{
    Bitmap = BitmapSource.Create(5, 1, 96, 96, PixelFormats.Bgra32, null, pixels, 20),
    BgraPixels = pixels,
    Width = 5,
    Height = 1,
    Stride = 20
};

var region = new Int32Rect(1, 0, 3, 1);
var corrected = ScreenCaptureService.CropRegion(snapshot, region, autoCorrectColors: true);
ExpectPixels(corrected, [0, 0, 0, 255, 128, 128, 128, 255, 255, 255, 255, 255]);

if (new AppSettings().AutoCorrectColors || snapshot.GetPixelHex(2, 0) != "#877D74")
    throw new Exception("Correction must be opt-in and leave the color picker unchanged.");
ExpectPixels(ScreenCaptureService.CropRegion(snapshot, region), pixels[4..16]);

// Solid colors and images already spanning the full range need no correction.
ExpectPixels(ScreenCaptureService.CropRegion(snapshot, new Int32Rect(2, 0, 1, 1), true), pixels[8..12]);
ExpectPixels(ScreenCaptureService.CropRegion(snapshot, new Int32Rect(0, 0, 5, 1), true), pixels);

SingleInstanceTests.Run();
BackgroundWorkTests.Run();
DeskflowClipboardTests.Run();
await WindowCaptureTests.RunAsync();
PreviewClickTests.Run(shotFolder: args.FirstOrDefault());
await VerifyRecordingAsync();

static async Task VerifyRecordingAsync()
{
    string folder = Directory.CreateTempSubdirectory("CleanSnap-test-").FullName;
    try
    {
        var settings = new AppSettings { SaveFolder = Path.GetRelativePath(Environment.CurrentDirectory, folder) };
        string file = ScreenshotStorageService.NewCapturePath(settings, DateTime.Now, "mp4");
        if (!Path.IsPathFullyQualified(file) || !folder.Equals(Path.GetDirectoryName(file), StringComparison.OrdinalIgnoreCase))
            throw new Exception("The recording path cannot be opened by Windows media APIs.");

        // An off-center red mark with transparent surroundings, at the recorder's padded size.
        var ink = new byte[320 * 180 * 4];
        for (int y = 20; y < 60; y++)
            for (int x = 32; x < 96; x++)
                ink[(y * 320 + x) * 4 + 2] = ink[(y * 320 + x) * 4 + 3] = 255;
        var bitmap = BitmapSource.Create(320, 180, 96, 96, PixelFormats.Pbgra32, null, ink, 320 * 4);
        bitmap.Freeze();
        var marks = new CaptureResult { Image = bitmap, PixelWidth = 320, PixelHeight = 180 };
        var options = ImageExport.Encode(marks, CancellationToken.None);
        foreach (var option in options)
        {
            string path = Path.Combine(folder, $"{option.Format}.{option.Extension}");
            await EditorExport.SaveImageAsync(option, path, CancellationToken.None);
            var data = File.ReadAllBytes(path);
            var decoded = BitmapDecoder.Create(new MemoryStream(data), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (!data.SequenceEqual(option.Bytes) || decoded.Frames[0].PixelWidth != 320 || decoded.Frames[0].PixelHeight != 180
                || (option.Extension == "png" ? decoded is not PngBitmapDecoder : decoded is not JpegBitmapDecoder))
                throw new Exception($"The {option.Format} copy doesn't match the measured image.");
        }
        Console.WriteLine("Reopened the measured PNG and JPEG copies.");
        var jpegs = options.Where(o => o.Extension == "jpg").ToArray();
        if (jpegs.Length < 2 || jpegs[0].Bytes.SequenceEqual(jpegs[^1].Bytes))
            throw new Exception("The highest and lowest JPEG quality settings produced the same file.");

        int frames = 0;
        using var stop = new CancellationTokenSource();
        var layout = new RecordingLayout(new System.Drawing.Size(319, 179));
        using (var stream = File.Open(file, FileMode.CreateNew, FileAccess.ReadWrite))
        {
            bool saved = await VideoRecorder.EncodeAsync(stream, layout, _ =>
            {
                if (++frames == 37) stop.Cancel();
                var pixels = new byte[319 * 179 * 4];
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    // White lead-in and tail should disappear. Blue then green should remain.
                    if (frames <= 8 || frames > 28) pixels[i] = pixels[i + 1] = pixels[i + 2] = 255;
                    else pixels[i + (frames <= 18 ? 0 : 1)] = 255;
                    pixels[i + 3] = 255;
                }
                return Task.FromResult(pixels);
            }, stop.Token).WaitAsync(TimeSpan.FromSeconds(20));
            if (!saved || frames < 37) throw new Exception("Recording stopped before the stop request.");
        }

        var clip = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(file));
        var video = clip.GetVideoEncodingProperties();
        if (video.Width != 320 || video.Height != 180 || clip.OriginalDuration.TotalSeconds < 1.3)
            throw new Exception("The saved MP4 has incorrect dimensions or duration.");
        var original = File.ReadAllBytes(file);
        var range = new ClipRange(clip.OriginalDuration / 3, clip.OriginalDuration * 0.75);
        var edited = Path.Combine(folder, "copy.mp4");
        await EditorExport.SaveClipAsync(clip, range, marks, edited, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
        var copy = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(edited));
        var size = copy.GetVideoEncodingProperties();
        if (size.Width != 320 || size.Height != 180 || (copy.OriginalDuration - range.Length).Duration().TotalSeconds > 0.09
            || !original.SequenceEqual(File.ReadAllBytes(file)) || clip.TrimmedDuration != clip.OriginalDuration)
            throw new Exception("Trimmed MP4 changed size, has the wrong duration or modified the source.");

        var view = new MediaComposition();
        view.Clips.Add(copy);
        foreach (var (fraction, channel) in new[] { (0.15, 0), (0.85, 1) })
        {
            using var frame = await view.GetThumbnailAsync(copy.OriginalDuration * fraction, 320, 180, VideoFramePrecision.NearestFrame);
            using var stream = frame.AsStreamForRead();
            var sample = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var bgra = new FormatConvertedBitmap(sample, PixelFormats.Bgra32, null, 0);
            var pixel = new byte[4];
            bgra.CopyPixels(new Int32Rect(64, 40, 1, 1), pixel, 4, 0);
            if (pixel[2] < 180 || pixel[0] > 60 || pixel[1] > 60) throw new Exception("The red mark is missing.");
            bgra.CopyPixels(new Int32Rect(235, 110, 1, 1), pixel, 4, 0);
            if (pixel[channel] < 180 || pixel[2] > 60 || pixel[1 - channel] > 60)
                throw new Exception("The mark obscured the video or the wrong frames were exported.");
        }
        Console.WriteLine("Reopened a trimmed 320 × 180 MP4 with the same red mark on the blue and green frames.");
    }
    finally
    {
        Directory.Delete(folder, recursive: true);
    }
}

static void ExpectPixels(CaptureResult capture, byte[] expected)
{
    var actual = new byte[capture.PixelWidth * capture.PixelHeight * 4];
    capture.Image.CopyPixels(actual, capture.PixelWidth * 4, 0);
    if (!actual.SequenceEqual(expected))
        throw new Exception($"Expected {Convert.ToHexString(expected)}, got {Convert.ToHexString(actual)}");
}
