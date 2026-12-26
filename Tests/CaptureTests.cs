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
    string file = Path.Combine(Path.GetTempPath(), $"CleanSnap-test-{Guid.NewGuid():N}.mp4");
    try
    {
        int frames = 0;
        using var stop = new CancellationTokenSource();
        var layout = new RecordingLayout(new System.Drawing.Size(319, 179));
        using (var stream = File.Open(file, FileMode.CreateNew, FileAccess.ReadWrite))
        {
            bool saved = await VideoRecorder.EncodeAsync(stream, layout, _ =>
            {
                if (++frames == 13) stop.Cancel();
                var pixels = new byte[319 * 179 * 4];
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    pixels[i] = (byte)(frames * 12);
                    pixels[i + 3] = 255;
                }
                return Task.FromResult(pixels);
            }, stop.Token).WaitAsync(TimeSpan.FromSeconds(20));
            if (!saved || frames < 13) throw new Exception("Recording stopped before the stop request.");
        }

        var clip = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(file));
        var video = clip.GetVideoEncodingProperties();
        if (video.Width != 320 || video.Height != 180 || clip.OriginalDuration.TotalSeconds < 0.3)
            throw new Exception("The saved MP4 has incorrect dimensions or duration.");
        Console.WriteLine("Reopened a finalized 320 × 180 MP4 after stopping the encoder.");
    }
    finally
    {
        File.Delete(file);
    }
}

static void ExpectPixels(CaptureResult capture, byte[] expected)
{
    var actual = new byte[capture.PixelWidth * capture.PixelHeight * 4];
    capture.Image.CopyPixels(actual, capture.PixelWidth * 4, 0);
    if (!actual.SequenceEqual(expected))
        throw new Exception($"Expected {Convert.ToHexString(expected)}, got {Convert.ToHexString(actual)}");
}
