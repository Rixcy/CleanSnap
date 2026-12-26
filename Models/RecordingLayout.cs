using System.Drawing;

namespace CleanSnap.Models;

internal readonly record struct RecordingLayout(Size Source)
{
    // H.264 needs even dimensions. Pad small and odd captures without reading outside the selection.
    public int Width => Math.Max(64, (Source.Width + 1) & ~1);
    public int Height => Math.Max(64, (Source.Height + 1) & ~1);

    public byte[] Pad(byte[] pixels)
    {
        if (Width == Source.Width && Height == Source.Height) return pixels;
        var padded = new byte[checked(Width * Height * 4)];
        int stride = Source.Width * 4;
        for (int row = 0; row < Source.Height; row++)
            Buffer.BlockCopy(pixels, row * stride, padded, row * Width * 4, stride);
        return padded;
    }
}
