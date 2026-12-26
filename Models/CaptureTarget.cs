using System.Drawing;

namespace CleanSnap.Models;

public readonly record struct CaptureTarget(Rectangle Bounds, nint Window = 0)
{
    public static CaptureTarget? WindowAt(IEnumerable<CaptureTarget> frontToBack, Point cursor, Rectangle desktop)
    {
        foreach (var target in frontToBack)
        {
            if (!target.Bounds.Contains(cursor)) continue;
            var visible = Rectangle.Intersect(target.Bounds, desktop);
            if (visible.Width >= 4 && visible.Height >= 4)
                return target with { Bounds = visible };
        }
        return null;
    }
}

internal sealed class CaptureSelectionMode
{
    public bool PickingWindow { get; private set; }
    public bool Moving { get; private set; }
    private bool _moved;

    public void PressSpace(bool dragging)
    {
        if (dragging)
        {
            Moving = true;
            _moved = false;
        }
        else
        {
            PickingWindow = !PickingWindow;
        }
    }

    public void PointerMoved()
    {
        if (Moving) _moved = true;
    }

    public void ReleaseSpace()
    {
        if (Moving && !_moved) PickingWindow = true;
        Moving = false;
    }
}
