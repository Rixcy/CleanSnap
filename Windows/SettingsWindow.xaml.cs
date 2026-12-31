using System.Windows;
using System.Windows.Controls;
using CleanSnap.Models;
using CleanSnap.Services;

namespace CleanSnap.Windows;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    public bool SettingsSaved { get; private set; }

    public SettingsWindow(AppSettings settings, GlobalHotkeyHook hotkeyHook)
    {
        InitializeComponent();
        _settings = settings;
        Shortcuts.Initialize(this, hotkeyHook, settings);
        Preview.LoadFrom(settings);
        ShareHotkeyCheck.IsChecked = settings.ShareHotkeyWithDeskflow;
        SaveFolderTextBox.Text = settings.SaveFolder;
        PrefixTextBox.Text = settings.FileNamePrefix;
        FormatComboBox.SelectedIndex = settings.ImageFormat.Equals("JPEG", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        AutoSaveCheck.IsChecked = settings.AutoSave;
        AutoCopyCheck.IsChecked = settings.AutoCopyToClipboard;
        WindowShadowCheck.IsChecked = settings.WindowShadow;
        AutoCorrectColorsCheck.IsChecked = settings.AutoCorrectColors;
        ShowOverlayCheck.IsChecked = settings.ShowQuickAccessOverlay;
        HideAfterPasteCheck.IsChecked = settings.HidePreviewAfterPaste;
        ShowGuidelinesCheck.IsChecked = settings.ShowGuidelines;
        ShowLoupeCheck.IsChecked = settings.ShowMagnifierLoupe;
        StartWithWindowsCheck.IsChecked = settings.StartWithWindows || StartupManager.IsRegisteredForStartup();
    }

    internal static void ChooseFolder(Window owner, System.Windows.Controls.TextBox folder)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Choose a folder for screenshots and recordings",
            InitialDirectory = string.IsNullOrWhiteSpace(folder.Text) ? AppSettings.DefaultSaveFolder : folder.Text.Trim()
        };
        if (dialog.ShowDialog(owner) == true) folder.Text = dialog.FolderName;
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e) => ChooseFolder(this, SaveFolderTextBox);

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        string folder = string.IsNullOrWhiteSpace(SaveFolderTextBox.Text)
            ? AppSettings.DefaultSaveFolder
            : SaveFolderTextBox.Text.Trim();
        ScreenshotStorageService.OpenFolder(folder);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        _settings.ScreenshotShortcut = Shortcuts.Shortcut;
        Preview.ApplyTo(_settings);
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
        _settings.StartWithWindows = StartWithWindowsCheck.IsChecked == true;
        StartupManager.SetStartWithWindows(_settings.StartWithWindows);
        _settings.EnsureSaveFolder();
        _settings.Save();
        SettingsSaved = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
