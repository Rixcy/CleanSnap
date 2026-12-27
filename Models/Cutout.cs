using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Point = System.Windows.Point;

namespace CleanSnap.Models;

// Keep paths, not a full-resolution snapshot for each undo. Null means every frame.
internal sealed record EdgeStroke(bool Restore, double Diameter, int? Frame, List<Point> Points)
{
    public bool AppliesTo(int frame) => Frame == null || Frame == frame;
}

internal sealed class Cutout(int width, byte[] original, byte[] automatic, bool hasSubject)
{
    private byte[]? _edited;
    private readonly int _height = original.Length / (4 * width);
    public bool HasSubject { get; } = hasSubject;

    // Replay the same strokes after undo, on seek and during MOV export. Restore samples
    // this frame's original pixels, never pixels copied from an earlier video frame.
    public WriteableBitmap Render(IEnumerable<EdgeStroke> strokes, int frame = 0, byte[]? ink = null)
    {
        _edited = null;
        foreach (var stroke in strokes)
        {
            if (!stroke.AppliesTo(frame)) continue;
            Point from = stroke.Points[0];
            foreach (var to in stroke.Points)
            {
                Paint(stroke, from, to);
                from = to;
            }
        }

        if (ink != null)
        {
            // All layers are premultiplied. Marks always sit above the corrected cutout.
            _edited ??= (byte[])automatic.Clone();
            for (int p = 0; p < ink.Length; p += 4)
            {
                if (ink[p + 3] == 0) continue;
                int remaining = 255 - ink[p + 3];
                for (int c = p; c < p + 4; c++)
                    _edited[c] = (byte)(ink[c] + (_edited[c] * remaining + 127) / 255);
            }
        }

        var image = new WriteableBitmap(width, _height, 96, 96, PixelFormats.Pbgra32, null);
        image.WritePixels(new Int32Rect(0, 0, width, _height), _edited ?? automatic, width * 4, 0);
        return image;
    }

    public void Extend(EdgeStroke stroke, Point to, WriteableBitmap image)
    {
        var points = stroke.Points;
        if (points.Count > 0 && points[^1] == to) return;
        var dirty = Paint(stroke, points.Count == 0 ? to : points[^1], to);
        points.Add(to);
        if (!dirty.IsEmpty)
            image.WritePixels(dirty, _edited!, width * 4, (dirty.Y * width + dirty.X) * 4);
    }

    private Int32Rect Paint(EdgeStroke stroke, Point from, Point to)
    {
        // Distance to the segment gives round ends, continuous fast drags and a
        // one-pixel antialiased rim. Clip the work to this segment's bounds.
        double reach = (stroke.Diameter + 1) / 2;
        int left = Math.Max(0, (int)Math.Floor(Math.Min(from.X, to.X) - reach));
        int top = Math.Max(0, (int)Math.Floor(Math.Min(from.Y, to.Y) - reach));
        int right = Math.Min(width, (int)Math.Ceiling(Math.Max(from.X, to.X) + reach));
        int bottom = Math.Min(_height, (int)Math.Ceiling(Math.Max(from.Y, to.Y) + reach));
        if (right <= left || bottom <= top) return Int32Rect.Empty;

        _edited ??= (byte[])automatic.Clone();
        var segment = to - from;
        double lengthSquared = segment.LengthSquared;
        for (int y = top; y < bottom; y++)
        for (int x = left; x < right; x++)
        {
            var delta = new Point(x + 0.5, y + 0.5) - from;
            double t = lengthSquared == 0 ? 0 : Math.Clamp(delta * segment / lengthSquared, 0, 1);
            double amount = Math.Min(1, reach - (delta - t * segment).Length);
            if (amount <= 0) continue;
            int p = (y * width + x) * 4;
            for (int c = p; c < p + 4; c++)
            {
                int target = stroke.Restore ? original[c] : 0;
                _edited[c] = (byte)Math.Round(_edited[c] + amount * (target - _edited[c]));
            }
        }
        return new Int32Rect(left, top, right - left, bottom - top);
    }
}
