using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using CleanSnap.Models;

namespace CleanSnap.Services;

internal static class WindowPicker
{
    private const int ExtendedFrameBounds = 9;
    private const int Cloaked = 14;
    private const int Transparent = 0x20;
    private delegate bool EnumWindow(nint hwnd, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindow callback, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hwnd, StringBuilder name, int size);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out RECT bounds);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out RECT value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);

    // Snapshot z-order before showing our own full-screen window.
    public static List<CaptureTarget> Snapshot()
    {
        var windows = new List<CaptureTarget>();
        var name = new StringBuilder(256);
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd) ||
                (NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE) & Transparent) != 0 ||
                (DwmGetWindowAttribute(hwnd, Cloaked, out int hidden, sizeof(int)) == 0 && hidden != 0))
                return true;

            GetClassName(hwnd, name, name.Capacity);
            if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                return true;

            if (DwmGetWindowAttribute(hwnd, ExtendedFrameBounds, out RECT rect, Marshal.SizeOf<RECT>()) != 0 &&
                !GetWindowRect(hwnd, out rect))
                return true;

            var bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            if (bounds.Width >= 4 && bounds.Height >= 4)
                windows.Add(new CaptureTarget(bounds, hwnd));
            return true;
        }, 0);
        return windows;
    }
}
