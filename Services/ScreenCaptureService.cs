using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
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

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;

        try
        {
            memDc = NativeMethods.CreateCompatibleDC(screenDc);
            hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
            oldBitmap = NativeMethods.SelectObject(memDc, hBitmap);

            NativeMethods.BitBlt(
                memDc, 0, 0, width, height,
                screenDc, left, top,
                NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT);

            NativeMethods.SelectObject(memDc, oldBitmap);
            oldBitmap = IntPtr.Zero;

            using var gdiBitmap = Image.FromHbitmap(hBitmap);
            var rect = new Rectangle(0, 0, width, height);
            var bitmapData = gdiBitmap.LockBits(rect, ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                int stride = Math.Abs(bitmapData.Stride);
                var pixels = new byte[stride * height];
                Marshal.Copy(bitmapData.Scan0, pixels, 0, pixels.Length);

                // Force opaque alpha channel so WPF displays crisp colors without transparency artifacts
                for (int i = 3; i < pixels.Length; i += 4)
                    pixels[i] = 255;

                var bmpSource = BitmapSource.Create(
                    width,
                    height,
                    96.0,
                    96.0,
                    PixelFormats.Bgra32,
                    null,
                    pixels,
                    stride);
                bmpSource.Freeze();

                return new VirtualScreenSnapshot
                {
                    Bitmap = bmpSource,
                    BgraPixels = pixels,
                    Stride = stride,
                    VirtualLeft = left,
                    VirtualTop = top,
                    Width = width,
                    Height = height
                };
            }
            finally
            {
                gdiBitmap.UnlockBits(bitmapData);
            }
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero && memDc != IntPtr.Zero)
                NativeMethods.SelectObject(memDc, oldBitmap);
            if (hBitmap != IntPtr.Zero)
                NativeMethods.DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero)
                NativeMethods.DeleteDC(memDc);
            if (screenDc != IntPtr.Zero)
                NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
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
