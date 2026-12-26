using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace CleanSnap.Services;

internal sealed class RegionFrame : IDisposable
{
    private readonly Rectangle _bounds;
    private readonly nint _dc, _bitmap, _previous, _pixels;

    public RegionFrame(Rectangle bounds)
    {
        _bounds = bounds;
        var info = new BitmapInfoHeader
        {
            Size = Marshal.SizeOf<BitmapInfoHeader>(),
            Width = bounds.Width,
            Height = -bounds.Height, // Top-down BGRA, matching WPF and the encoder.
            Planes = 1,
            BitCount = 32
        };
        var screen = NativeMethods.GetDC(0);
        if (screen == 0) throw new InvalidOperationException("The desktop is unavailable.");
        try { _dc = NativeMethods.CreateCompatibleDC(screen); }
        finally { NativeMethods.ReleaseDC(0, screen); }
        _bitmap = CreateDIBSection(_dc, ref info, 0, out _pixels, 0, 0);
        if (_dc != 0 && _bitmap != 0) _previous = NativeMethods.SelectObject(_dc, _bitmap);
        if (_previous == 0)
        {
            Dispose();
            throw new InvalidOperationException("Could not allocate the screen capture buffer.");
        }
    }

    public byte[] Capture(bool includeCursor)
    {
        var screen = NativeMethods.GetDC(0);
        if (screen == 0) throw new InvalidOperationException("The desktop is unavailable.");
        try
        {
            if (!NativeMethods.BitBlt(_dc, 0, 0, _bounds.Width, _bounds.Height, screen, _bounds.X, _bounds.Y,
                NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT))
                throw new Win32Exception();
            if (includeCursor) DrawCursor();
            GdiFlush();
            var pixels = GC.AllocateUninitializedArray<byte>(checked(_bounds.Width * _bounds.Height * 4));
            Marshal.Copy(_pixels, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            NativeMethods.ReleaseDC(0, screen);
        }
    }

    public void Dispose()
    {
        if (_previous != 0) NativeMethods.SelectObject(_dc, _previous);
        if (_bitmap != 0) NativeMethods.DeleteObject(_bitmap);
        if (_dc != 0) NativeMethods.DeleteDC(_dc);
    }

    private void DrawCursor()
    {
        var cursor = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (GetCursorInfo(ref cursor) && cursor.Flags == 1 && GetIconInfo(cursor.Handle, out var icon))
        {
            try
            {
                DrawIconEx(_dc, cursor.Position.X - _bounds.X - icon.HotspotX,
                    cursor.Position.Y - _bounds.Y - icon.HotspotY, cursor.Handle, 0, 0, 0, 0, 3);
            }
            finally
            {
                if (icon.Mask != 0) NativeMethods.DeleteObject(icon.Mask);
                if (icon.Color != 0) NativeMethods.DeleteObject(icon.Color);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size, Width, Height;
        public ushort Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, ref BitmapInfoHeader info, uint usage,
        out nint bits, nint section, uint offset);

    [DllImport("gdi32.dll")]
    private static extern bool GdiFlush();

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size, Flags;
        public nint Handle;
        public Point Position;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public int IsIcon, HotspotX, HotspotY;
        public nint Mask, Color;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CursorInfo info);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(nint handle, out IconInfo info);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int width, int height,
        int step, nint brush, int flags);
}
