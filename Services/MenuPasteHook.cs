using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Media.Imaging;
using CleanSnap.Models;

namespace CleanSnap.Services;

/// <summary>
/// Notices when Paste is picked from a right-click menu. Windows does not announce pastes, so this
/// asks for the name of the item under the first left click after a right click.
/// Call <see cref="SetEnabled"/> and <see cref="Dispose"/> on the same thread, which needs a message loop.
/// </summary>
internal sealed class MenuPasteHook : IDisposable
{
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private IntPtr _hookId;
    private bool _menuMayBeOpen;

    /// <summary>Raised on a background thread with the copied capture that was pasted.</summary>
    public event Action<BitmapSource>? Pasted;

    public MenuPasteHook() => _proc = HookCallback;

    public void SetEnabled(bool enabled)
    {
        if (enabled == (_hookId != IntPtr.Zero)) return;
        if (enabled)
        {
            _hookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _proc,
                NativeMethods.GetModuleHandle(null), 0);
            return;
        }
        NativeMethods.UnhookWindowsHookEx(_hookId);
        _hookId = IntPtr.Zero;
        _menuMayBeOpen = false;
    }

    public void Dispose() => SetEnabled(false);

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        int msg = wParam.ToInt32();
        if (nCode >= 0 && msg is NativeMethods.WM_RBUTTONDOWN or NativeMethods.WM_LBUTTONDOWN)
        {
            bool rightClick = msg == NativeMethods.WM_RBUTTONDOWN;
            if ((rightClick || _menuMayBeOpen) && ScreenshotStorageService.GetCurrentCopiedImage() is { } image)
            {
                // MSLLHOOKSTRUCT starts with the pointer position
                var point = Marshal.PtrToStructure<NativeMethods.POINT>(lParam);
                // The mouse waits for this callback, so ask the other app in the background. The menu closes when
                // the button is released; asking once on the right click makes the answer that matters come sooner.
                Task.Run(() =>
                {
                    if (IsPasteAt(point) && !rightClick) Pasted?.Invoke(image);
                });
            }
            _menuMayBeOpen = rightClick;
        }
        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private static bool IsPasteAt(NativeMethods.POINT point)
    {
        try
        {
            // Fetch everything in one request, before the menu can close
            var request = new CacheRequest();
            request.Add(AutomationElement.NameProperty);
            request.Add(AutomationElement.AcceleratorKeyProperty);
            request.Add(AutomationElement.IsEnabledProperty);
            using (request.Activate())
            {
                var item = AutomationElement.FromPoint(new System.Windows.Point(point.X, point.Y)).Cached;
                return item.IsEnabled && MenuLabel.IsPaste(item.Name, item.AcceleratorKey);
            }
        }
        catch
        {
            return false; // The menu has closed, or the app does not describe its controls
        }
    }
}
