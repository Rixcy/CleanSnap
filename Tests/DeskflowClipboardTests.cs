using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using CleanSnap.Services;

static class DeskflowClipboardTests
{
    public static void Run()
    {
        // The image was queued at 10. A prior CleanSnap job wrote 11, then Deskflow supplied 12.
        if (!ScreenshotStorageService.CanPublish(10, 10, null) ||
            !ScreenshotStorageService.CanPublish(10, 11, 11) ||
            ScreenshotStorageService.CanPublish(10, 12, 11) ||
            ScreenshotStorageService.CanPublish(10, 12, null))
            throw new Exception("A pending screenshot would overwrite a newer copy or skip a queued capture.");

        using var worker = new DispatcherThread("Deskflow test");
        worker.Wait(() =>
        {
            // Register and tear down on the same turn, before processing any clipboard messages.
            using var listener = DeskflowClipboard.Listen() ?? throw new Exception("Could not register clipboard listener.");
        });

        const uint deskflow = 0xc001;
        if (!DeskflowClipboard.IsImageOnly([deskflow, 8, 2, 9, 17], deskflow) ||
            DeskflowClipboard.IsImageOnly([8, 2, 17], deskflow) ||
            DeskflowClipboard.IsImageOnly([deskflow, 17, 8, 2], deskflow) ||
            DeskflowClipboard.IsImageOnly([deskflow, 8, 13], deskflow) ||
            DeskflowClipboard.IsImageOnly([deskflow, 8, 15], deskflow) ||
            DeskflowClipboard.IsImageOnly([deskflow, 8, 0xc002], deskflow) ||
            DeskflowClipboard.IsImageOnly([deskflow], deskflow))
            throw new Exception("Only Deskflow image-only transfers should be considered.");

        // A Mac BITMAPV5HEADER with BGRA masks and two top-down rows, red above blue.
        byte[] data = new byte[124 + 16];
        void Field(int offset, int value) => BitConverter.TryWriteBytes(data.AsSpan(offset), value);
        Field(0, 124);
        Field(4, 2);
        Field(8, -2);
        Field(12, 1 | (32 << 16));
        Field(16, 3);
        Field(20, 16);
        Field(40, 0xff0000);
        Field(44, 0xff00);
        Field(48, 0xff);
        Field(52, unchecked((int)0xff000000));
        Field(56, 0x73524742);
        Field(108, 4);
        Field(124, unchecked((int)0xffff0000));
        Field(128, unchecked((int)0xffff0000));
        Field(132, unchecked((int)0xff0000ff));
        Field(136, unchecked((int)0xff0000ff));

        VerifyTransfer(data);
        VerifyTransfer(data, failFirstWrite: true);
        var input = GCHandle.Alloc(data, GCHandleType.Pinned);
        try
        {
            nint Convert(int size) => DeskflowClipboard.MakeStandardBitmap(input.AddrOfPinnedObject(), size);
            if (Convert(40) != 0 || Convert(data.Length - 1) != 0)
                throw new Exception("A truncated bitmap was accepted.");
            foreach (var (offset, value) in new[] { (0, 40), (4, int.MaxValue), (8, int.MinValue), (8, 2),
                (12, 1 | (24 << 16)), (16, 0), (20, 15), (32, 1), (40, 0xff), (112, 124) })
            {
                int before = BitConverter.ToInt32(data, offset);
                Field(offset, value);
                if (Convert(data.Length) != 0) throw new Exception($"Unexpected bitmap accepted at offset {offset}.");
                Field(offset, before);
            }
        }
        finally { input.Free(); }

        Field(4, 2230);
        Field(8, -1264);
        Field(20, 2230 * 1264 * 4);
        Array.Resize(ref data, 124 + 2230 * 1264 * 4);
        VerifyTransfer(data);
        Console.WriteLine("Decoded red over blue, preserved the original and Deskflow marker, and converted a 2230 x 1264 image.");
        Console.WriteLine("Mixed, unrelated and malformed copies were skipped. A failed write restored the original format.");
    }

    // Use real Win32 movable memory. Only the clipboard slots are simulated.
    private static void VerifyTransfer(byte[] bitmap, bool failFirstWrite = false)
    {
        const uint deskflow = 0xc001, dib = 8, dibV5 = 17;
        var slots = new Dictionary<uint, nint>();
        bool Clear()
        {
            foreach (var value in slots.Values) DeskflowClipboard.GlobalFree(value);
            slots.Clear();
            return true;
        }
        bool fail = failFirstWrite;
        nint Write(uint format, nint handle)
        {
            if (fail) { fail = false; return 0; }
            slots.Add(format, handle);
            return handle;
        }
        try
        {
            slots[deskflow] = Allocate([42]);
            slots[dib] = Allocate(bitmap);
            DeskflowClipboard.Repair(deskflow, id => slots[id], Clear, Write);
            uint original = failFirstWrite ? dib : dibV5;
            if (fail || !slots.ContainsKey(original) || !slots.ContainsKey(deskflow))
                throw new Exception("The image or its Deskflow marker was lost.");
            Inspect(slots[original], ptr =>
            {
                var bytes = new byte[bitmap.Length];
                Marshal.Copy(ptr, bytes, 0, bytes.Length);
                if (!bitmap.SequenceEqual(bytes)) throw new Exception("The original image changed.");
            });
            Inspect(slots[deskflow], ptr =>
            {
                if (Marshal.ReadByte(ptr) != 42) throw new Exception("The Deskflow marker changed.");
            });
            if (!failFirstWrite && bitmap.Length == 140) Inspect(slots[dib], VerifyPixels);
        }
        finally { Clear(); }
    }

    private static nint Allocate(byte[] data)
    {
        var memory = DeskflowClipboard.GlobalAlloc(0x42, (nuint)data.Length);
        Inspect(memory, ptr => Marshal.Copy(data, 0, ptr, data.Length));
        return memory;
    }

    private static void Inspect(nint memory, Action<nint> action)
    {
        nint ptr = DeskflowClipboard.GlobalLock(memory);
        if (ptr == 0) throw new Exception("Could not lock bitmap memory.");
        try { action(ptr); }
        finally { DeskflowClipboard.GlobalUnlock(memory); }
    }

    private static void VerifyPixels(nint dib)
    {
        // Prefix a BMP file header so the Windows decoder can open the DIB without touching the clipboard.
        byte[] file = new byte[14 + 40 + 16];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        file[2] = (byte)file.Length;
        file[10] = 14 + 40;
        Marshal.Copy(dib, file, 14, file.Length - 14);
        if (BitConverter.ToInt32(file, 14) != 40 || BitConverter.ToInt32(file, 22) != 2 ||
            BitConverter.ToInt32(file, 30) != 0)
            throw new Exception("Expected a bottom-up BI_RGB bitmap.");
        using var stream = new MemoryStream(file);
        var image = new BmpBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var pixels = new byte[16];
        image.CopyPixels(pixels, 8, 0);
        if (pixels[0] != 0 || pixels[2] != 255 || pixels[12] != 255 || pixels[14] != 0)
            throw new Exception("Windows could not read the red and blue pixels in the correct order.");
    }
}
