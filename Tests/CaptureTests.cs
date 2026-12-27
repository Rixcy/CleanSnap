using System.Buffers.Binary;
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

        using var remover = new BackgroundRemover();
        var still = BitmapSource.Create(319, 179, 96, 96, PixelFormats.Bgra32, null, Scene(12), 319 * 4);
        var subject = remover.Remove(still);
        var preview = subject.Render([]);
        var erase = new EdgeStroke(false, 10, 0, []);
        subject.Extend(erase, new Point(80, 96), preview);
        subject.Extend(erase, new Point(136, 96), preview);
        var restore = new EdgeStroke(true, 6, 0, []);
        subject.Extend(restore, new Point(124, 96), preview);
        var replay = subject.Render([erase, restore]);
        var png = ImageExport.Encode(new CaptureResult { Image = replay }, CancellationToken.None, transparent: true).Single();
        if (!subject.HasSubject || png.Extension != "png") throw new Exception("A cutout must offer only transparent PNG.");
        ExpectCutout(new MemoryStream(png.Bytes), left: true, marked: false);
        foreach (BitmapSource image in new BitmapSource[] { preview, BitmapFrame.Create(new MemoryStream(png.Bytes)) })
        {
            var pixel = new byte[4];
            image.CopyPixels(new Int32Rect(108, 96, 1, 1), pixel, 4, 0);
            if (pixel[3] != 0) throw new Exception("A fast erase left a gap.");
            image.CopyPixels(new Int32Rect(124, 96, 1, 1), pixel, 4, 0);
            if (pixel.Min() != 255) throw new Exception("Restore did not bring back the original pixel.");
        }
        Console.WriteLine("Checked erase and restore in the live preview and reopened transparent PNG.");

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
                return Task.FromResult(Scene(frames));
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
        await EditorExport.SaveClipAsync(clip, range, marks, null, [], edited, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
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

        string mov = Path.Combine(folder, "cutout.mov");
        int first = (int)Math.Round(range.Start.TotalSeconds * 24, MidpointRounding.AwayFromZero);
        EdgeStroke[] touchUps = [new(true, 16, null, [new Point(235, 110)]),
                                 new(false, 8, first + 1, [new Point(235, 110)]),
                                 new(false, 16, null, [new Point(64, 40)])];
        await EditorExport.SaveClipAsync(clip, range, marks, remover, touchUps, mov, CancellationToken.None).WaitAsync(TimeSpan.FromMinutes(2));
        // Windows doesn't ship a PNG-in-MOV decoder. Use the movie's sample index to reopen the PNGs.
        var movie = File.ReadAllBytes(mov);
        int ReadInt(int offset) => BinaryPrimitives.ReadInt32BigEndian(movie.AsSpan(offset));
        int sizes = movie.AsSpan().LastIndexOf("stsz"u8);
        int count = ReadInt(sizes + 12);
        int start = ReadInt(movie.AsSpan().LastIndexOf("stco"u8) + 12);
        if (Math.Abs(count / 24.0 - range.Length.TotalSeconds) > 1.0 / 48 || !original.SequenceEqual(File.ReadAllBytes(file)))
            throw new Exception("The cutout has the wrong duration or modified the source.");
        for (int i = 0; i < count; i++)
        {
            int sizeInBytes = ReadInt(sizes + 16 + 4 * i);
            var sample = BitmapFrame.Create(new MemoryStream(movie, start, sizeInBytes));
            var pixel = new byte[4];
            sample.CopyPixels(new Int32Rect(235, 110, 1, 1), pixel, 4, 0);
            if (pixel[3] != (i == 1 ? 0 : 255)) throw new Exception("A single-frame stroke moved after trimming.");
            if (i == count / 6 || i == count * 5 / 6)
            {
                ExpectCutout(new MemoryStream(movie, start, sizeInBytes), left: i < count / 2, marked: true);
                if (pixel[i < count / 2 ? 0 : 1] < 180) throw new Exception("Restore must sample each frame's own background.");
            }
            start += sizeInBytes;
        }
        Console.WriteLine("Reopened moving cutouts with transparent backgrounds and a stationary red mark.");
    }
    finally
    {
        Directory.Delete(folder, recursive: true);
    }
}

static byte[] Scene(int frame)
{
    // White lead-in and tail. The disc moves right as the background changes from blue to green.
    var pixels = new byte[319 * 179 * 4];
    for (int i = 0; i < pixels.Length; i += 4)
    {
        int dx = i / 4 % 319 - (frame <= 18 ? 115 : 184), dy = i / 4 / 319 - 110;
        if (frame <= 8 || frame > 28 || dx * dx + dy * dy < 36 * 36)
            pixels[i] = pixels[i + 1] = pixels[i + 2] = 255;
        else pixels[i + (frame <= 18 ? 0 : 1)] = 255;
        pixels[i + 3] = 255;
    }
    return pixels;
}

static void ExpectCutout(Stream png, bool left, bool marked)
{
    var frame = BitmapFrame.Create(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    var image = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
    var pixel = new byte[4];
    if ((image.PixelWidth, image.PixelHeight) != (marked ? (320, 180) : (319, 179)))
        throw new Exception("Background removal resized the canvas.");
    image.CopyPixels(new Int32Rect(left ? 115 : 184, 110, 1, 1), pixel, 4, 0);
    if (pixel.Min() < 235) throw new Exception("The white subject is missing.");
    image.CopyPixels(new Int32Rect(left ? 184 : 115, 110, 1, 1), pixel, 4, 0);
    if (pixel[3] > 20) throw new Exception("The old subject position isn't transparent.");
    image.CopyPixels(new Int32Rect(64, 40, 1, 1), pixel, 4, 0);
    if (marked ? !pixel.SequenceEqual(new byte[] { 0, 0, 255, 255 }) : pixel[3] > 20)
        throw new Exception("The red mark must remain visible over the removed background.");
}

static void ExpectPixels(CaptureResult capture, byte[] expected)
{
    var actual = new byte[capture.PixelWidth * capture.PixelHeight * 4];
    capture.Image.CopyPixels(actual, capture.PixelWidth * 4, 0);
    if (!actual.SequenceEqual(expected))
        throw new Exception($"Expected {Convert.ToHexString(expected)}, got {Convert.ToHexString(actual)}");
}
