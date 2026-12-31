using System.Drawing;
using CleanSnap.Models;

namespace CleanSnap.Services;

// Render the backdrop once, then reuse it for every frame of the same window.
internal sealed class WindowShadow
{
    private readonly Rectangle _window;
    private readonly byte[] _backdrop;
    public Size Size { get; }

    public WindowShadow(Size source, bool recording)
    {
        int margin = Math.Clamp((Math.Min(source.Width, source.Height) + 10) / 20, 20, 80);
        Size = new Size(source.Width + 2 * margin, source.Height + 2 * margin);
        if (recording)
        {
            // Include encoder padding in the backdrop instead of adding a black edge later.
            var layout = new RecordingLayout(Size);
            Size = new Size(layout.Width, layout.Height);
        }
        _window = new Rectangle((Size.Width - source.Width) / 2, (Size.Height - source.Height) / 2,
            source.Width, source.Height);
        _backdrop = new byte[checked(Size.Width * Size.Height * 4)];

        // A blurred rectangle separates into two soft edges along each axis.
        double[] Coverage(int length, int start, int end, double offset) => Enumerable.Range(0, length)
            .Select(i => (Math.Tanh((i + 0.5 - offset - start) / (margin * 0.36))
                        - Math.Tanh((i + 0.5 - offset - end) / (margin * 0.36))) / 2).ToArray();
        var horizontal = Coverage(Size.Width, _window.Left, _window.Right, 0);
        var vertical = Coverage(Size.Height, _window.Top, _window.Bottom, margin * 0.18);
        for (int y = 0, i = 0; y < Size.Height; y++)
        for (int x = 0; x < Size.Width; x++, i += 4)
        {
            int shade = (int)Math.Round(54 * horizontal[x] * vertical[y]);
            _backdrop[i] = (byte)(246 - shade);
            _backdrop[i + 1] = (byte)(242 - shade);
            _backdrop[i + 2] = (byte)(239 - shade);
            _backdrop[i + 3] = 255;
        }
    }

    public byte[] Render(ReadOnlySpan<byte> pixels)
    {
        var output = GC.AllocateUninitializedArray<byte>(_backdrop.Length);
        int stride = _window.Width * 4;
        int end = 0;
        for (int y = 0; y < _window.Height; y++)
        {
            // Copy just the exposed backdrop between rows, not a second full frame.
            int dest = ((_window.Top + y) * Size.Width + _window.Left) * 4;
            _backdrop.AsSpan(end, dest - end).CopyTo(output.AsSpan(end));
            var row = output.AsSpan(dest, stride);
            pixels.Slice(y * stride, stride).CopyTo(row);
            end = dest + stride;
            for (int i = 0; i < stride; i += 4)
            {
                // Windows Graphics Capture delivers premultiplied BGRA, including rounded corners.
                int transparent = 255 - row[i + 3];
                if (transparent == 0) continue;
                for (int c = i; c < i + 3; c++)
                    row[c] = (byte)Math.Min(255, row[c] + (_backdrop[dest + c] * transparent + 127) / 255);
                row[i + 3] = 255;
            }
        }
        _backdrop.AsSpan(end).CopyTo(output.AsSpan(end));
        return output;
    }
}
