using System.Drawing;

namespace CleanSnap.Models;

internal readonly record struct RecordingLayout(Size Source)
{
    public const int FramesPerSecond = 24;
    public static readonly TimeSpan FrameInterval = TimeSpan.FromSeconds(1.0 / FramesPerSecond);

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

internal readonly record struct ClipRange(TimeSpan Start, TimeSpan End)
{
    public TimeSpan Length => End - Start;

    public bool IsValid(TimeSpan duration) => Start >= TimeSpan.Zero && End <= duration && End > Start
        && (Length >= RecordingLayout.FrameInterval || Length == duration);

    public TimeSpan PlayFrom(TimeSpan position) => position >= Start && position < End ? position : Start;
}
