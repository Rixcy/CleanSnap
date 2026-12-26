using System.Drawing;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CleanSnap.Models;

namespace CleanSnap.Services;

public static class ScreenCaptureService
{
    /// <summary>
    /// Captures the entire virtual screen across all monitors in exact physical pixels,
    /// returning both a frozen WPF BitmapSource and the raw BGRA buffer for instant
    /// magnifier loupe rendering and color inspection.
    /// </summary>
    public static VirtualScreenSnapshot CaptureVirtualScreen()
    {
        int left = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        int top = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        int width = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        int height = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);

        if (width <= 0) width = 1920;
        if (height <= 0) height = 1080;

        using var region = new RegionFrame(new Rectangle(left, top, width, height));
        var pixels = region.Capture(includeCursor: false);
        for (int i = 3; i < pixels.Length; i += 4)
            pixels[i] = 255;

        int stride = width * 4;
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        bitmap.Freeze();
        return new VirtualScreenSnapshot
        {
            Bitmap = bitmap,
            BgraPixels = pixels,
            Stride = stride,
            VirtualLeft = left,
            VirtualTop = top,
            Width = width,
            Height = height
        };
    }

    public static CaptureResult CropRegion(VirtualScreenSnapshot snapshot, Int32Rect physicalRect, bool autoCorrectColors = false)
    {
        int x = Math.Clamp(physicalRect.X, 0, snapshot.Width - 1);
        int y = Math.Clamp(physicalRect.Y, 0, snapshot.Height - 1);
        int w = Math.Clamp(physicalRect.Width, 1, snapshot.Width - x);
        int h = Math.Clamp(physicalRect.Height, 1, snapshot.Height - y);

        var cropped = new CroppedBitmap(snapshot.Bitmap, new Int32Rect(x, y, w, h));
        // Materialize into a standalone frozen BitmapSource so the large full-screen snapshot can be GC'd
        int stride = w * 4;
        var cropPixels = new byte[stride * h];
        cropped.CopyPixels(cropPixels, stride, 0);
        return CreateCapture(cropPixels, w, h, autoCorrectColors);
    }

    internal static async Task<CaptureResult> CaptureWindowAsync(nint hwnd, bool autoCorrectColors)
    {
        using var window = new WindowCapture(hwnd, includeCursor: false);
        var pixels = await window.ReadAsync(CancellationToken.None)
            ?? throw new InvalidOperationException("The window is no longer available. Select it again.");
        return CreateCapture(pixels, window.Size.Width, window.Size.Height, autoCorrectColors);
    }

    private static CaptureResult CreateCapture(byte[] cropPixels, int w, int h, bool autoCorrectColors)
    {
        if (autoCorrectColors)
            ColorCorrection.Apply(cropPixels);

        var standalone = BitmapSource.Create(
            w, h, 96.0, 96.0, PixelFormats.Bgra32, null, cropPixels, w * 4);
        standalone.Freeze();

        return new CaptureResult
        {
            Image = standalone,
            PixelWidth = w,
            PixelHeight = h,
            CapturedAt = DateTime.Now
        };
    }
}
