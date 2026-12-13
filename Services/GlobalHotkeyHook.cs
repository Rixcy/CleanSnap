using System.Diagnostics;
using System.Runtime.InteropServices;
using CleanSnap.Models;

namespace CleanSnap.Services;

/// <summary>
/// Uses a low-level Windows keyboard hook (WH_KEYBOARD_LL) so we can reliably
/// intercept system-reserved shortcuts such as Win + Shift + S before Windows
/// Snipping Tool receives them, without requiring administrator privileges or
/// registry edits.
/// </summary>
public sealed class GlobalHotkeyHook : IDisposable
{
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private IntPtr _hookId = IntPtr.Zero;
    private bool _disposed;
    private bool _hotkeyHeld;
    private bool _swallowedTriggerDown;

    // Track modifiers directly from LL hook events (faster & more reliable than GetAsyncKeyState alone)
    private bool _lWinDown, _rWinDown;
    private bool _lShiftDown, _rShiftDown;
    private bool _lCtrlDown, _rCtrlDown;
    private bool _lAltDown, _rAltDown;

    private bool _needWin = true;
    private bool _needCtrl;
    private bool _needAlt;
    private bool _needShift = true;
    private int _targetVk = 0x53; // 'S'

    public bool IsPaused { get; set; }
    public bool IsInstalled => _hookId != IntPtr.Zero;

    /// <summary>
    /// Optional hook-level recorder callback: (vk, win, ctrl, alt, shift) => consumeKey.
    /// Allows recording Win+Shift+S or other Win-key shortcuts in Settings without
    /// Windows Explorer / Snipping Tool intercepting them.
    /// </summary>
    public Func<int, bool, bool, bool, bool, bool>? KeyRecorderCallback { get; set; }

    public event Action? HotkeyPressed;

    public GlobalHotkeyHook()
    {
        _proc = HookCallback;
    }

    public void Configure(AppSettings settings)
    {
        _needWin = settings.HotkeyWin;
        _needCtrl = settings.HotkeyCtrl;
        _needAlt = settings.HotkeyAlt;
        _needShift = settings.HotkeyShift;
        _targetVk = settings.HotkeyVirtualKey;
        _hotkeyHeld = false;
    }

    public bool Install()
    {
        if (_hookId != IntPtr.Zero)
            return true;

        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        IntPtr moduleHandle = NativeMethods.GetModuleHandle(curModule?.ModuleName);
        _hookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _proc, moduleHandle, 0);
        return _hookId != IntPtr.Zero;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            var kb = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);

            // Ignore synthetic/injected events (such as our own mask key)
            if ((kb.flags & NativeMethods.LLKHF_INJECTED) == 0)
            {
                int vk = (int)kb.vkCode;
                bool isKeyDown = msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN;
                bool isKeyUp = msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP;

                UpdateTrackedModifier(vk, isKeyDown, isKeyUp);

                var recorder = KeyRecorderCallback;
                if (recorder is not null)
                {
                    if (isKeyDown && !IsModifierVk(vk))
                    {
                        var (win, ctrl, alt, shift) = GetCurrentModifiers();
                        if (win)
                            NativeMethods.SendWinMaskKey();
                        if (recorder(vk, win, ctrl, alt, shift))
                            return (IntPtr)1;
                    }
                    return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

                if (!IsPaused)
                {
                    if (isKeyUp)
                    {
                        if (vk == _targetVk)
                        {
                            _hotkeyHeld = false;
                            if (_swallowedTriggerDown)
                            {
                                _swallowedTriggerDown = false;
                                return (IntPtr)1;
                            }
                        }
                    }
                    else if (isKeyDown)
                    {
                        if (vk == _targetVk && ModifiersMatch())
                        {
                            if (!_hotkeyHeld)
                            {
                                _hotkeyHeld = true;
                                _swallowedTriggerDown = true;

                                // Prevent Start Menu from popping up when Win key is released
                                if (_needWin)
                                    NativeMethods.SendWinMaskKey();

                                HotkeyPressed?.Invoke();
                            }

                            // Swallow the trigger key so Windows Snipping Tool does not activate
                            return (IntPtr)1;
                        }
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private static bool IsModifierVk(int vk) => vk is
        NativeMethods.VK_SHIFT or NativeMethods.VK_LSHIFT or NativeMethods.VK_RSHIFT or
        NativeMethods.VK_CONTROL or NativeMethods.VK_LCONTROL or NativeMethods.VK_RCONTROL or
        NativeMethods.VK_MENU or NativeMethods.VK_LMENU or NativeMethods.VK_RMENU or
        NativeMethods.VK_LWIN or NativeMethods.VK_RWIN;

    private void UpdateTrackedModifier(int vk, bool isDown, bool isUp)
    {
        if (!isDown && !isUp) return;
        bool state = isDown;
        switch (vk)
        {
            case NativeMethods.VK_LWIN: _lWinDown = state; break;
            case NativeMethods.VK_RWIN: _rWinDown = state; break;
            case NativeMethods.VK_LSHIFT: _lShiftDown = state; break;
            case NativeMethods.VK_RSHIFT: _rShiftDown = state; break;
            case NativeMethods.VK_LCONTROL: _lCtrlDown = state; break;
            case NativeMethods.VK_RCONTROL: _rCtrlDown = state; break;
            case NativeMethods.VK_LMENU: _lAltDown = state; break;
            case NativeMethods.VK_RMENU: _rAltDown = state; break;
        }
    }

    private (bool Win, bool Ctrl, bool Alt, bool Shift) GetCurrentModifiers()
    {
        bool winDown = _lWinDown || _rWinDown || IsKeyDown(NativeMethods.VK_LWIN) || IsKeyDown(NativeMethods.VK_RWIN);
        bool ctrlDown = _lCtrlDown || _rCtrlDown || IsKeyDown(NativeMethods.VK_CONTROL) || IsKeyDown(NativeMethods.VK_LCONTROL) || IsKeyDown(NativeMethods.VK_RCONTROL);
        bool altDown = _lAltDown || _rAltDown || IsKeyDown(NativeMethods.VK_MENU) || IsKeyDown(NativeMethods.VK_LMENU) || IsKeyDown(NativeMethods.VK_RMENU);
        bool shiftDown = _lShiftDown || _rShiftDown || IsKeyDown(NativeMethods.VK_SHIFT) || IsKeyDown(NativeMethods.VK_LSHIFT) || IsKeyDown(NativeMethods.VK_RSHIFT);
        return (winDown, ctrlDown, altDown, shiftDown);
    }

    private bool ModifiersMatch()
    {
        var (winDown, ctrlDown, altDown, shiftDown) = GetCurrentModifiers();
        return winDown == _needWin
            && ctrlDown == _needCtrl
            && altDown == _needAlt
            && shiftDown == _needShift;
    }

    private static bool IsKeyDown(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
