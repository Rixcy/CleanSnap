using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using WinRT;

namespace CleanSnap.Services;

internal sealed class WindowCapture : IDisposable
{
    private readonly GraphicsCaptureItem _item;
    private readonly IDirect3DDevice _device;
    private readonly Direct3D11CaptureFramePool _pool;
    private readonly GraphicsCaptureSession _session;
    private readonly Size _sourceSize;
    private readonly WindowShadow? _shadow;
    private readonly bool _autoCorrectColors;
    private readonly byte[]? _scratch;
    private volatile bool _closed;
    private byte[]? _lastFrame;
    public Size Size => _shadow?.Size ?? _sourceSize;

    public WindowCapture(nint hwnd, bool recording, bool shadow, bool autoCorrectColors = false)
    {
        if (!GraphicsCaptureSession.IsSupported())
            throw new InvalidOperationException("Window capture is unavailable. Drag a region instead.");

        _item = CreateItem(hwnd);
        var size = _item.Size;
        _sourceSize = new Size(size.Width, size.Height);
        _autoCorrectColors = autoCorrectColors;
        if (shadow)
        {
            _shadow = new WindowShadow(_sourceSize, recording);
            _scratch = new byte[checked(size.Width * size.Height * 4)];
        }
        _device = CreateDevice();
        try
        {
            _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device,
                DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
            _session = _pool.CreateCaptureSession(_item);
            _item.Closed += OnClosed;
            _session.IsCursorCaptureEnabled = recording;
            _session.StartCapture();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void OnClosed(GraphicsCaptureItem sender, object args) => _closed = true;

    public async Task<byte[]?> ReadAsync(CancellationToken stop)
    {
        // A static window may not submit a new frame on each encoder tick.
        for (int attempt = 0; attempt < 200 && !_closed && !stop.IsCancellationRequested; attempt++)
        {
            using var frame = _pool.TryGetNextFrame();
            if (frame is null)
            {
                if (_lastFrame != null) return _lastFrame;
                await Task.Delay(10);
                continue;
            }

            if (frame.ContentSize.Width != _sourceSize.Width || frame.ContentSize.Height != _sourceSize.Height)
                return null;

            using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface);
            var pixels = _scratch ?? new byte[checked(_sourceSize.Width * _sourceSize.Height * 4)];
            bitmap.CopyToBuffer(pixels.AsBuffer());
            if (_autoCorrectColors) ColorCorrection.Apply(pixels);
            _lastFrame = _shadow?.Render(pixels) ?? pixels;
            return _lastFrame;
        }
        return null;
    }

    public void Dispose()
    {
        _item.Closed -= OnClosed;
        _session?.Dispose();
        _pool?.Dispose();
        _device.Dispose();
    }

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        nint CreateForWindow(nint hwnd, in Guid iid);
    }

    private static GraphicsCaptureItem CreateItem(nint hwnd)
    {
        var factory = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        var item = factory.CreateForWindow(hwnd, new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"));
        try { return GraphicsCaptureItem.FromAbi(item); }
        finally { Marshal.Release(item); }
    }

    [DllImport("d3d11.dll", PreserveSig = false)]
    private static extern void D3D11CreateDevice(nint adapter, int driverType, nint software, int flags,
        nint levels, int levelCount, int sdkVersion, out nint device, nint level, nint context);

    [DllImport("d3d11.dll", PreserveSig = false)]
    private static extern void CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);

    private static IDirect3DDevice CreateDevice()
    {
        const int hardware = 1, bgraSupport = 0x20, sdkVersion = 7;
        D3D11CreateDevice(0, hardware, 0, bgraSupport, 0, 0, sdkVersion, out var device, 0, 0);
        nint dxgi = 0, inspectable = 0;
        try
        {
            var iidDxgiDevice = new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device, ref iidDxgiDevice, out dxgi));
            CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable);
            return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable);
        }
        finally
        {
            if (inspectable != 0) Marshal.Release(inspectable);
            if (dxgi != 0) Marshal.Release(dxgi);
            Marshal.Release(device);
        }
    }
}
