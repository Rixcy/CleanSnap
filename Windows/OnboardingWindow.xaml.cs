using System.Windows;
using System.Windows.Controls;
using CleanSnap.Models;
using CleanSnap.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;

namespace CleanSnap.Windows;

public partial class OnboardingWindow : Window
{
    private readonly AppSettings _settings;
    private int _step = 1;
    public bool Completed { get; private set; }

    public OnboardingWindow(AppSettings settings, GlobalHotkeyHook hotkeyHook)
    {
        InitializeComponent();
        _settings = settings;
        Shortcuts.Initialize(this, hotkeyHook, settings);
        if (!hotkeyHook.IsInstalled)
        {
            Status.Foreground = Brushes.Khaki;
            Status.Text = "Shortcuts unavailable";
            StatusHint.Text = "Use the CleanSnap tray menu to capture.";
        }
        if (settings.HasCompletedOnboarding) SkipButton.Content = "Keep Current Settings";
        WindowShadowCheck.IsChecked = settings.WindowShadow;
        SaveFolderTextBox.Text = settings.SaveFolder;
        AutoSaveCheck.IsChecked = settings.AutoSave;
        AutoCopyCheck.IsChecked = settings.AutoCopyToClipboard;
        FormatComboBox.SelectedIndex = settings.ImageFormat.Equals("JPEG", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        Preview.LoadFrom(settings);
        StartWithWindowsCheck.IsChecked = settings.StartWithWindows || StartupManager.IsRegisteredForStartup();
        UpdateStepVisuals();
    }

    private void UpdateStepVisuals()
    {
        var accent = (Brush)FindResource("Snap");
        var muted = (Brush)FindResource("Muted");
        var track = (Brush)FindResource("Track");
        void SetStep(int index, Border circle, TextBlock label, StackPanel panel)
        {
            bool active = index == _step;
            circle.Background = active ? accent : track;
            var number = (TextBlock)circle.Child;
            number.Text = index < _step ? "✓" : index.ToString();
            number.Foreground = active ? Background : index < _step ? accent : muted;
            label.Foreground = active ? Foreground : muted;
            panel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }
        SetStep(1, Step1, CaptureLabel, CapturePanel);
        SetStep(2, Step2, FolderLabel, FolderPanel);
        SetStep(3, Step3, PreviewLabel, PreviewPanel);
        Line1.Fill = _step > 1 ? accent : track;
        Line2.Fill = _step > 2 ? accent : track;
        BackButton.Visibility = _step > 1 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = _step == 3 ? "Save  ✓" : "Next  →";
        Page.ScrollToTop();
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e) => SettingsWindow.ChooseFolder(this, SaveFolderTextBox);

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        _step--;
        UpdateStepVisuals();
    }

    private void NextButton_Click(object sender, RoutedEventArgs e)
    {
        if (_step < 3)
        {
            _step++;
            UpdateStepVisuals();
            return;
        }

        _settings.ScreenshotShortcut = Shortcuts.Shortcut;
        _settings.WindowShadow = WindowShadowCheck.IsChecked == true;
        _settings.SaveFolder = string.IsNullOrWhiteSpace(SaveFolderTextBox.Text)
            ? AppSettings.DefaultSaveFolder
            : SaveFolderTextBox.Text.Trim();
        _settings.AutoSave = AutoSaveCheck.IsChecked == true;
        _settings.AutoCopyToClipboard = AutoCopyCheck.IsChecked == true;
        _settings.ImageFormat = (FormatComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "PNG";
        Preview.ApplyTo(_settings);
        _settings.StartWithWindows = StartWithWindowsCheck.IsChecked == true;
        StartupManager.SetStartWithWindows(_settings.StartWithWindows);
        Finish();
    }

    private void SkipButton_Click(object sender, RoutedEventArgs e) => Finish();

    private void Finish()
    {
        _settings.HasCompletedOnboarding = true;
        _settings.EnsureSaveFolder();
        _settings.Save();
        Completed = true;
        Close();
    }
}
