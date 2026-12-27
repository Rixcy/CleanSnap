using System.IO;
using System.Windows.Media.Imaging;

namespace CleanSnap.Models;

public sealed class CaptureResult
{
    private readonly Lazy<byte[]> _png;

    public CaptureResult() => _png = new(() => Encode(new PngBitmapEncoder()));

    public required BitmapSource Image { get; init; }
    public int PixelWidth { get; init; }
    public int PixelHeight { get; init; }
    public DateTime CapturedAt { get; init; } = DateTime.Now;
    public string? SavedFilePath { get; set; }

    /// <summary>The image as PNG. Encoded once, because a full screen takes a few hundred milliseconds.</summary>
    public byte[] Png => _png.Value;

    public string DimensionsText => $"{PixelWidth} × {PixelHeight}";

    internal byte[] Jpeg(int quality) => Encode(new JpegBitmapEncoder { QualityLevel = quality });

    private byte[] Encode(BitmapEncoder encoder)
    {
        encoder.Frames.Add(BitmapFrame.Create(Image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}

internal sealed record ImageExport(string Format, string Extension, byte[] Bytes)
{
    public string Size => Bytes.Length switch
    {
        < 1_000 => $"{Bytes.Length} B",
        < 1_000_000 => $"{Bytes.Length / 1_000.0:N1} KB",
        _ => $"{Bytes.Length / 1_000_000.0:N2} MB"
    };

    public static ImageExport[] Encode(CaptureResult capture, CancellationToken token, bool transparent = false)
    {
        if (transparent) return [new("Transparent PNG", "png", capture.Png)];
        var options = new List<ImageExport> { new("PNG", "png", capture.Png) };
        foreach (int quality in new[] { 92, 70, 45 })
        {
            token.ThrowIfCancellationRequested();
            options.Add(new($"JPEG {quality}%", "jpg", capture.Jpeg(quality)));
        }
        return options.ToArray();
    }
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
