using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CleanSnap.Services;

/// <summary>Adapts the Mac bitmap that Deskflow 1.27 puts in the Windows CF_DIB slot.</summary>
internal sealed class DeskflowClipboard : NativeWindow, IDisposable
{
    private const uint Bitmap = 2, Dib = 8, Palette = 9, DibV5 = 17;
    private const uint Movable = 2, ZeroInit = 0x40;
    private const int ClipboardUpdate = 0x031D;
    private readonly uint _marker = RegisterClipboardFormat("Deskflow Ownership");

    private DeskflowClipboard() { }

    public static DeskflowClipboard? Listen()
    {
        var listener = new DeskflowClipboard();
        if (listener._marker == 0) return null;
        try
        {
            listener.CreateHandle(new CreateParams { Parent = -3 }); // HWND_MESSAGE
            if (AddClipboardFormatListener(listener.Handle)) return listener;
            listener.DestroyHandle();
        }
        catch (System.ComponentModel.Win32Exception) { }
        return null;
    }

    public void Dispose()
    {
        RemoveClipboardFormatListener(Handle);
        DestroyHandle();
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == ClipboardUpdate && GetClipboardOwner() != Handle &&
            IsClipboardFormatAvailable(_marker) && IsClipboardFormatAvailable(Dib))
            RepairAsync(NativeMethods.GetClipboardSequenceNumber());
        base.WndProc(ref message);
    }

    private async void RepairAsync(uint sequence)
    {
        for (int attempt = 0; attempt < 5 && Handle != 0; attempt++)
        {
            if (NativeMethods.GetClipboardSequenceNumber() != sequence) return;
            if (OpenClipboard(Handle))
            {
                try
                {
                    if (NativeMethods.GetClipboardSequenceNumber() == sequence && IsImageOnly(Formats(), _marker))
                        Repair(_marker, GetClipboardData, EmptyClipboard, SetClipboardData);
                }
                finally { CloseClipboard(); }
                return;
            }
            await Task.Delay(20);
        }
    }

    private static IEnumerable<uint> Formats()
    {
        for (uint id = EnumClipboardFormats(0); id != 0; id = EnumClipboardFormats(id))
            yield return id;
        if (Marshal.GetLastWin32Error() != 0) yield return 0;
    }

    // A single DIB can advertise three other formats synthesized by Windows.
    internal static bool IsImageOnly(IEnumerable<uint> formats, uint marker)
    {
        bool deskflow = false, image = false;
        foreach (uint format in formats)
        {
            if (format == marker) deskflow = true;
            else if (format == Dib) image = true;
            else if (!image || format is not (Bitmap or Palette or DibV5)) return false;
        }
        return deskflow && image;
    }

    internal static void Repair(uint markerFormat, Func<uint, nint> read, Func<bool> takeOwnership,
        Func<uint, nint, nint> write)
    {
        nint source = read(Dib);
        if (source == 0) return;
        nuint size = GlobalSize(source);
        if (size is < V5Size or > 128 * 1024 * 1024) return;
        nint ptr = GlobalLock(source);
        if (ptr == 0) return;
        nint standard;
        try { standard = MakeStandardBitmap(ptr, (int)size); }
        finally { GlobalUnlock(source); }
        if (standard == 0) return;

        // Prepare every handle before taking ownership. Keep the V5 data and Deskflow's
        // marker so alpha-aware apps retain the original and Deskflow won't send it back.
        nint original = 0, marker = 0;
        try
        {
            nint tag = read(markerFormat);
            if (tag == 0 || GlobalSize(tag) is 0 or > 16) return;
            marker = OleDuplicateData(tag, markerFormat, Movable);
            original = OleDuplicateData(source, Dib, Movable);
            if (original == 0 || marker == 0 || !takeOwnership()) return;
            bool converted = Publish(Dib, ref standard);
            Publish(converted ? DibV5 : Dib, ref original);
            Publish(markerFormat, ref marker);
        }
        finally
        {
            if (standard != 0) GlobalFree(standard);
            if (original != 0) GlobalFree(original);
            if (marker != 0) GlobalFree(marker);
        }

        bool Publish(uint format, ref nint memory)
        {
            if (write(format, memory) == 0) return false;
            memory = 0; // Windows owns the handle now.
            return true;
        }
    }

    private const int V5Size = 124;

    [StructLayout(LayoutKind.Explicit, Size = V5Size)]
    private struct BitmapV5Header
    {
        [FieldOffset(0)] public BitmapInfoHeader Info;
        [FieldOffset(40)] public uint RedMask;
        [FieldOffset(44)] public uint GreenMask;
        [FieldOffset(48)] public uint BlueMask;
        [FieldOffset(52)] public uint AlphaMask;
        [FieldOffset(112)] public uint ProfileData;
        [FieldOffset(116)] public uint ProfileSize;
    }

    internal static nint MakeStandardBitmap(nint source, int size)
    {
        const int bitFields = 3;
        if (size < V5Size) return 0;
        var v5 = Marshal.PtrToStructure<BitmapV5Header>(source);
        var header = v5.Info;
        if (header.Size != V5Size || header.Width <= 0 || header.Height >= 0 ||
            header.Planes != 1 || header.BitCount != 32 || header.Compression != bitFields ||
            header.ClrUsed != 0 || v5.ProfileData != 0 || v5.ProfileSize != 0 ||
            v5.RedMask != 0x00ff0000 || v5.GreenMask != 0x0000ff00 ||
            v5.BlueMask != 0x000000ff || v5.AlphaMask != 0xff000000)
            return 0;

        long pixels = -(long)header.Height * header.Width;
        if (pixels > (size - V5Size) / 4) return 0;
        int bytes = (int)pixels * 4;
        // GlobalSize may include alignment padding at the end of the allocation.
        if (size - V5Size - bytes >= 16 || (header.SizeImage != 0 && header.SizeImage != bytes)) return 0;

        header.Size = Marshal.SizeOf<BitmapInfoHeader>();
        header.Height = -header.Height;
        header.Compression = 0; // BI_RGB with bottom-up rows
        header.SizeImage = bytes;
        nint result = GlobalAlloc(Movable | ZeroInit, (nuint)(header.Size + bytes));
        if (result == 0) return 0;
        nint dest = GlobalLock(result);
        if (dest == 0) { GlobalFree(result); return 0; }
        try
        {
            Marshal.StructureToPtr(header, dest, false);
            int stride = header.Width * 4;
            for (int row = 0; row < header.Height; row++)
                CopyMemory(dest + header.Size + (header.Height - row - 1) * stride,
                    source + V5Size + row * stride, (nuint)stride);
        }
        finally { GlobalUnlock(result); }
        return result;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(nint window);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(nint window);
    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint window);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern uint EnumClipboardFormats(uint previous);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint memory);
    [DllImport("ole32.dll")] private static extern nint OleDuplicateData(nint source, uint format, uint flags);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32.dll")] internal static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] internal static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] internal static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] internal static extern nint GlobalFree(nint memory);
    [DllImport("kernel32.dll", EntryPoint = "RtlMoveMemory")]
    private static extern void CopyMemory(nint dest, nint source, nuint count);
}
