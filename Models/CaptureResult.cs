using System.Windows.Media.Imaging;

namespace CleanSnap.Models;

public sealed class CaptureResult
{
    public required BitmapSource Image { get; init; }
    public int PixelWidth { get; init; }
    public int PixelHeight { get; init; }
    public DateTime CapturedAt { get; init; } = DateTime.Now;
    public string? SavedFilePath { get; set; }

    public string DimensionsText => $"{PixelWidth} × {PixelHeight}";
}

public sealed class VirtualScreenSnapshot
{
    public required BitmapSource Bitmap { get; init; }
    public required byte[] BgraPixels { get; init; }
    public int Stride { get; init; }
    public int VirtualLeft { get; init; }
    public int VirtualTop { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    public (byte R, byte G, byte B) GetPixelRgb(int x, int y)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height)
            return (0, 0, 0);

        int offset = y * Stride + x * 4;
        byte b = BgraPixels[offset];
        byte g = BgraPixels[offset + 1];
        byte r = BgraPixels[offset + 2];
        return (r, g, b);
    }

    public string GetPixelHex(int x, int y)
    {
        var (r, g, b) = GetPixelRgb(x, y);
        return $"#{r:X2}{g:X2}{b:X2}";
    }
}
