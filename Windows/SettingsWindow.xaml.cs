using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CleanSnap.Models;
using CleanSnap.Services;

namespace CleanSnap.Windows;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly GlobalHotkeyHook _hotkeyHook;

    private bool _recordingHotkey;
    private bool _pendingWin;
    private bool _pendingCtrl;
    private bool _pendingAlt;
    private bool _pendingShift;
    private int _pendingVk;

    public bool SettingsSaved { get; private set; }

    public SettingsWindow(AppSettings settings, GlobalHotkeyHook hotkeyHook)
    {
        InitializeComponent();
        _settings = settings;
        _hotkeyHook = hotkeyHook;

        LoadFromSettings();
        Closed += (_, _) =>
        {
            _hotkeyHook.KeyRecorderCallback = null;
            _hotkeyHook.IsPaused = false;
        };
    }

    private void LoadFromSettings()
    {
        _pendingWin = _settings.HotkeyWin;
        _pendingCtrl = _settings.HotkeyCtrl;
        _pendingAlt = _settings.HotkeyAlt;
        _pendingShift = _settings.HotkeyShift;
        _pendingVk = _settings.HotkeyVirtualKey;

        UpdateHotkeyPreview();

        ShareHotkeyCheck.IsChecked = _settings.ShareHotkeyWithDeskflow;
        SaveFolderTextBox.Text = _settings.SaveFolder;
        PrefixTextBox.Text = _settings.FileNamePrefix;
        FormatComboBox.SelectedIndex = _settings.ImageFormat.Equals("JPEG", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

        AutoSaveCheck.IsChecked = _settings.AutoSave;
        AutoCopyCheck.IsChecked = _settings.AutoCopyToClipboard;
        WindowShadowCheck.IsChecked = _settings.WindowShadow;
        AutoCorrectColorsCheck.IsChecked = _settings.AutoCorrectColors;
        ShowOverlayCheck.IsChecked = _settings.ShowQuickAccessOverlay;
        HideAfterPasteCheck.IsChecked = _settings.HidePreviewAfterPaste;
        ShowGuidelinesCheck.IsChecked = _settings.ShowGuidelines;
        ShowLoupeCheck.IsChecked = _settings.ShowMagnifierLoupe;
        StartWithWindowsCheck.IsChecked = _settings.StartWithWindows || StartupManager.IsRegisteredForStartup();

        switch (AppSettings.NormalizeCorner(_settings.OverlayCorner))
        {
            case "TopLeft": CornerTopLeft.IsChecked = true; break;
            case "TopRight": CornerTopRight.IsChecked = true; break;
            case "BottomRight": CornerBottomRight.IsChecked = true; break;
            default: CornerBottomLeft.IsChecked = true; break;
        }

        int dismiss = _settings.AutoDismissSeconds;
        AutoDismissComboBox.SelectedIndex = dismiss switch
        {
            15 => 1,
            30 => 2,
            60 => 3,
            _ => 0
        };
    }

    private void UpdateHotkeyPreview()
    {
        var temp = new AppSettings
        {
            HotkeyWin = _pendingWin,
            HotkeyCtrl = _pendingCtrl,
            HotkeyAlt = _pendingAlt,
            HotkeyShift = _pendingShift,
            HotkeyVirtualKey = _pendingVk
        };
        HotkeyDisplayText.Text = temp.FormatHotkeyDisplay();
    }

    private void RecordHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        _recordingHotkey = !_recordingHotkey;

        if (_recordingHotkey)
        {
            _hotkeyHook.IsPaused = true;
            _hotkeyHook.KeyRecorderCallback = OnHookKeyRecorded;
            RecordHotkeyButton.Content = "Listening...";
            HotkeyHintText.Text = "Press your desired key combo now (Esc to cancel)...";
            Focus();
        }
        else
        {
            StopRecording();
        }
    }

    private bool OnHookKeyRecorded(int vk, bool win, bool ctrl, bool alt, bool shift)
    {
        if (vk == 0x1B) // VK_ESCAPE
        {
            Dispatcher.BeginInvoke(StopRecording);
            return true;
        }

        var shortcut = new CaptureShortcut(vk, win, ctrl, alt, shift);
        if (shortcut.ScreenshotError is { } error)
        {
            Dispatcher.BeginInvoke(() => HotkeyHintText.Text = error);
            return true;
        }

        Dispatcher.BeginInvoke(() =>
        {
            _pendingWin = win;
            _pendingCtrl = ctrl;
            _pendingAlt = alt;
            _pendingShift = shift;
            _pendingVk = vk;
            UpdateHotkeyPreview();
            StopRecording();
        });
        return true;
    }

    private void StopRecording()
    {
        _recordingHotkey = false;
        _hotkeyHook.KeyRecorderCallback = null;
        _hotkeyHook.IsPaused = false;
        RecordHotkeyButton.Content = "Change...";
        HotkeyHintText.Text = "Record video with Win + Shift + 5";
    }

    private void ResetHotkeyButton_Click(object sender, RoutedEventArgs e)
    {
        StopRecording();
        _pendingWin = true;
        _pendingCtrl = false;
        _pendingAlt = false;
        _pendingShift = true;
        _pendingVk = 0x53; // 'S'
        UpdateHotkeyPreview();
        HotkeyHintText.Text = "Record video with Win + Shift + 5";
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_recordingHotkey) return;

        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            StopRecording();
            return;
        }

        // Ignore lone modifier presses until a primary trigger key is pressed
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        bool winDown = IsDown(NativeMethods.VK_LWIN) || IsDown(NativeMethods.VK_RWIN);
        bool ctrlDown = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool altDown = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        bool shiftDown = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk <= 0) return;

        OnHookKeyRecorded(vk, winDown, ctrlDown, altDown, shiftDown);
    }

    private static bool IsDown(int vk) => (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Choose default folder for saved screenshots",
            UseDescriptionForTitle = true,
            InitialDirectory = string.IsNullOrWhiteSpace(SaveFolderTextBox.Text)
                ? AppSettings.DefaultSaveFolder
                : SaveFolderTextBox.Text
        };

        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            SaveFolderTextBox.Text = dlg.SelectedPath;
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        string folder = string.IsNullOrWhiteSpace(SaveFolderTextBox.Text)
            ? AppSettings.DefaultSaveFolder
            : SaveFolderTextBox.Text.Trim();
        ScreenshotStorageService.OpenFolder(folder);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.HotkeyWin = _pendingWin;
        _settings.HotkeyCtrl = _pendingCtrl;
        _settings.HotkeyAlt = _pendingAlt;
        _settings.HotkeyShift = _pendingShift;
        _settings.HotkeyVirtualKey = _pendingVk;
        _settings.ShareHotkeyWithDeskflow = ShareHotkeyCheck.IsChecked == true;

        _settings.SaveFolder = string.IsNullOrWhiteSpace(SaveFolderTextBox.Text)
            ? AppSettings.DefaultSaveFolder
            : SaveFolderTextBox.Text.Trim();

        _settings.FileNamePrefix = string.IsNullOrWhiteSpace(PrefixTextBox.Text)
            ? "CleanSnap"
            : PrefixTextBox.Text.Trim();

        _settings.ImageFormat = (FormatComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "PNG";

        _settings.AutoSave = AutoSaveCheck.IsChecked == true;
        _settings.AutoCopyToClipboard = AutoCopyCheck.IsChecked == true;
        _settings.WindowShadow = WindowShadowCheck.IsChecked == true;
        _settings.AutoCorrectColors = AutoCorrectColorsCheck.IsChecked == true;
        _settings.ShowQuickAccessOverlay = ShowOverlayCheck.IsChecked == true;
        _settings.HidePreviewAfterPaste = HideAfterPasteCheck.IsChecked == true;
        _settings.ShowGuidelines = ShowGuidelinesCheck.IsChecked == true;
        _settings.ShowMagnifierLoupe = ShowLoupeCheck.IsChecked == true;

        _settings.OverlayCorner =
            CornerTopLeft.IsChecked == true ? "TopLeft" :
            CornerTopRight.IsChecked == true ? "TopRight" :
            CornerBottomRight.IsChecked == true ? "BottomRight" :
            "BottomLeft";

        var dismissTag = (AutoDismissComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        _settings.AutoDismissSeconds = int.TryParse(dismissTag, out int sec) ? sec : 0;

        bool startWin = StartWithWindowsCheck.IsChecked == true;
        _settings.StartWithWindows = startWin;
        StartupManager.SetStartWithWindows(startWin);

        _settings.EnsureSaveFolder();
        _settings.Save();

        SettingsSaved = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
