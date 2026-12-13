using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CleanSnap.Models;
using CleanSnap.Services;

namespace CleanSnap.Windows;

public partial class OnboardingWindow : Window
{
    private readonly AppSettings _settings;
    private readonly GlobalHotkeyHook _hotkeyHook;

    private int _step = 1;
    private bool _recordingHotkey;
    private bool _pendingWin;
    private bool _pendingCtrl;
    private bool _pendingAlt;
    private bool _pendingShift;
    private int _pendingVk;

    public bool Completed { get; private set; }

    public OnboardingWindow(AppSettings settings, GlobalHotkeyHook hotkeyHook)
    {
        InitializeComponent();
        _settings = settings;
        _hotkeyHook = hotkeyHook;

        LoadInitialValues();
        UpdateStepVisuals();

        Closed += (_, _) =>
        {
            _hotkeyHook.KeyRecorderCallback = null;
            _hotkeyHook.IsPaused = false;
        };
    }

    private void LoadInitialValues()
    {
        _pendingWin = _settings.HotkeyWin;
        _pendingCtrl = _settings.HotkeyCtrl;
        _pendingAlt = _settings.HotkeyAlt;
        _pendingShift = _settings.HotkeyShift;
        _pendingVk = _settings.HotkeyVirtualKey;
        UpdateHotkeyPreview();

        SaveFolderTextBox.Text = _settings.SaveFolder;
        AutoSaveCheck.IsChecked = _settings.AutoSave;
        AutoCopyCheck.IsChecked = _settings.AutoCopyToClipboard;
        FormatComboBox.SelectedIndex = _settings.ImageFormat.Equals("JPEG", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

        switch (AppSettings.NormalizeCorner(_settings.OverlayCorner))
        {
            case "TopLeft": CornerTopLeft.IsChecked = true; break;
            case "TopRight": CornerTopRight.IsChecked = true; break;
            case "BottomRight": CornerBottomRight.IsChecked = true; break;
            default: CornerBottomLeft.IsChecked = true; break;
        }

        // Pre-check startup if already registered (e.g., via Inno Setup installer) or saved
        StartWithWindowsCheck.IsChecked = _settings.StartWithWindows || StartupManager.IsRegisteredForStartup();
    }

    private void UpdateStepVisuals()
    {
        StopRecording();

        Step1Panel.Visibility = _step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step2Panel.Visibility = _step == 2 ? Visibility.Visible : Visibility.Collapsed;
        Step3Panel.Visibility = _step == 3 ? Visibility.Visible : Visibility.Collapsed;

        SetPillState(PillStep1, _step == 1, _step > 1);
        SetPillState(PillStep2, _step == 2, _step > 2);
        SetPillState(PillStep3, _step == 3, false);

        BackButton.Visibility = _step > 1 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = _step == 3 ? "Finish & Start Capturing" : "Next →";
    }

    private static void SetPillState(Border pill, bool active, bool completed)
    {
        if (active)
        {
            pill.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(3, 105, 161));
            pill.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(56, 189, 248));
            if (pill.Child is TextBlock tb) tb.Foreground = System.Windows.Media.Brushes.White;
        }
        else if (completed)
        {
            pill.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(20, 83, 45));
            pill.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 197, 94));
            if (pill.Child is TextBlock tb) tb.Foreground = System.Windows.Media.Brushes.White;
        }
        else
        {
            pill.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59));
            pill.BorderBrush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85));
            if (pill.Child is TextBlock tb) tb.Foreground = new SolidColorBrush(System.Windows.Media.Color.FromRgb(203, 213, 225));
        }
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

        bool isFunctionOrPrtSc = vk == 0x2C || (vk >= 0x70 && vk <= 0x87);
        if (!win && !ctrl && !alt && !shift && !isFunctionOrPrtSc)
        {
            Dispatcher.BeginInvoke(() =>
                HotkeyHintText.Text = "Include a modifier (Win/Ctrl/Alt/Shift) or use a Function/PrtSc key");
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
        if (!_recordingHotkey) return;
        _recordingHotkey = false;
        _hotkeyHook.KeyRecorderCallback = null;
        _hotkeyHook.IsPaused = false;
        RecordHotkeyButton.Content = "Change...";
        HotkeyHintText.Text = "Global capture hotkey active across all apps";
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
        HotkeyHintText.Text = "Intercepts Win + Shift + S globally while CleanSnap is running";
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_recordingHotkey)
            e.Handled = true;
    }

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

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        if (_step > 1)
        {
            _step--;
            UpdateStepVisuals();
        }
    }

    private void NextButton_Click(object sender, RoutedEventArgs e)
    {
        if (_step < 3)
        {
            _step++;
            UpdateStepVisuals();
            return;
        }

        SaveAndFinish();
    }

    private void SkipButton_Click(object sender, RoutedEventArgs e)
    {
        // Keep defaults and mark onboarding complete
        _settings.HasCompletedOnboarding = true;
        _settings.EnsureSaveFolder();
        _settings.Save();
        Completed = true;
        Close();
    }

    private void SaveAndFinish()
    {
        _settings.HotkeyWin = _pendingWin;
        _settings.HotkeyCtrl = _pendingCtrl;
        _settings.HotkeyAlt = _pendingAlt;
        _settings.HotkeyShift = _pendingShift;
        _settings.HotkeyVirtualKey = _pendingVk;

        _settings.SaveFolder = string.IsNullOrWhiteSpace(SaveFolderTextBox.Text)
            ? AppSettings.DefaultSaveFolder
            : SaveFolderTextBox.Text.Trim();

        _settings.AutoSave = AutoSaveCheck.IsChecked == true;
        _settings.AutoCopyToClipboard = AutoCopyCheck.IsChecked == true;
        _settings.ImageFormat = (FormatComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "PNG";

        _settings.OverlayCorner =
            CornerTopLeft.IsChecked == true ? "TopLeft" :
            CornerTopRight.IsChecked == true ? "TopRight" :
            CornerBottomRight.IsChecked == true ? "BottomRight" :
            "BottomLeft";

        bool startWin = StartWithWindowsCheck.IsChecked == true;
        _settings.StartWithWindows = startWin;
        StartupManager.SetStartWithWindows(startWin);

        _settings.HasCompletedOnboarding = true;
        _settings.EnsureSaveFolder();
        _settings.Save();

        Completed = true;
        Close();
    }
}
