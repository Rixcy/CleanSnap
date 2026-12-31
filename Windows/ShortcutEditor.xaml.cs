using System.Windows;
using System.Windows.Input;
using CleanSnap.Models;
using CleanSnap.Services;
using Brushes = System.Windows.Media.Brushes;

namespace CleanSnap.Windows;

public partial class ShortcutEditor : System.Windows.Controls.UserControl
{
    private GlobalHotkeyHook _hook = null!;
    private bool _listening;
    public CaptureShortcut Shortcut { get; private set; }

    public ShortcutEditor()
    {
        InitializeComponent();
        RecordKeys.ItemsSource = CaptureShortcut.RecordLabel.Split(" + ");
        SizeChanged += (_, _) => Labels.Width = new GridLength(ActualWidth >= 400 ? 94 : 0);
        Change.LostKeyboardFocus += (_, _) => StopListening();
        IsVisibleChanged += (_, _) => { if (!IsVisible) StopListening(); };
    }

    public void Initialize(Window owner, GlobalHotkeyHook hook, AppSettings settings)
    {
        _hook = hook;
        owner.Deactivated += (_, _) => StopListening();
        owner.Closed += (_, _) => StopListening();
        SetShortcut(settings.ScreenshotShortcut);
    }

    private void SetShortcut(CaptureShortcut shortcut)
    {
        StopListening();
        Shortcut = shortcut;
        var display = new AppSettings { ScreenshotShortcut = shortcut }.FormatHotkeyDisplay();
        ScreenshotKeys.ItemsSource = display.Split(" + ");
        Reset.IsEnabled = shortcut != new AppSettings().ScreenshotShortcut;
    }

    private void Reset_Click(object sender, RoutedEventArgs e) => SetShortcut(new AppSettings().ScreenshotShortcut);

    private void Change_Click(object sender, RoutedEventArgs e)
    {
        if (_listening)
        {
            StopListening();
            return;
        }

        Change.Focus();
        _listening = true;
        _hook.IsPaused = true;
        _hook.KeyRecorderCallback = Record;
        Change.Content = "Cancel";
        Prompt.Foreground = Brushes.LightSkyBlue;
        Prompt.Text = "Press a shortcut, or Esc to cancel.";
        Prompt.Visibility = Visibility.Visible;
    }

    private void StopListening()
    {
        if (!_listening) return;
        _hook.KeyRecorderCallback = null;
        _hook.IsPaused = false;
        _listening = false;
        Change.Content = "Change…";
        Prompt.Visibility = Visibility.Collapsed;
    }

    private bool Record(int vk, bool win, bool ctrl, bool alt, bool shift)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!_listening) return;
            var shortcut = new CaptureShortcut(vk, win, ctrl, alt, shift);
            if (vk == 0x1B) StopListening();
            else if (shortcut.ScreenshotError is { } error)
            {
                Prompt.Foreground = Brushes.Khaki;
                Prompt.Text = error;
            }
            else SetShortcut(shortcut);
        });
        return true;
    }

    // Handle keys that bypass the global hook, including input from remappers.
    private void Editor_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_listening) return;
        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;

        int vk = KeyInterop.VirtualKeyFromKey(key);
        var mods = Keyboard.Modifiers;
        if (vk > 0) Record(vk, Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin),
            mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Alt), mods.HasFlag(ModifierKeys.Shift));
    }
}
