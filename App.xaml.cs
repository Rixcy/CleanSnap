using System.Drawing;
using System.IO;
using System.Windows;
using CleanSnap.Models;
using CleanSnap.Services;
using CleanSnap.Windows;
using WinForms = System.Windows.Forms;

namespace CleanSnap;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private AppSettings _settings = null!;
    private GlobalHotkeyHook _hotkeyHook = null!;
    private OverlayManager _overlayManager = null!;
    private WinForms.NotifyIcon? _trayIcon;
    private Icon? _trayIconGraphic;
    private WinForms.ToolStripMenuItem? _captureMenuItem;
    private WinForms.ToolStripMenuItem? _recentMenuItem;
    private SettingsWindow? _settingsWindow;
    private OnboardingWindow? _onboardingWindow;
    private bool _isCapturing;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, @"Local\CleanSnap_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        _settings = AppSettings.Load();
        _settings.EnsureSaveFolder();
        _overlayManager = new OverlayManager();

        _hotkeyHook = new GlobalHotkeyHook();
        _hotkeyHook.Configure(_settings);
        _hotkeyHook.HotkeyPressed += () => Dispatcher.BeginInvoke(() => StartRegionCapture(delayMs: 0));
        _hotkeyHook.Install();

        InitializeTrayIcon();

        bool forceOnboarding = e.Args.Any(a => a.Equals("--onboarding", StringComparison.OrdinalIgnoreCase));
        if (!_settings.HasCompletedOnboarding || forceOnboarding)
        {
            OpenOnboarding();
        }
        else
        {
            ShowReadyBalloon();
        }
    }

    private void ShowReadyBalloon()
    {
        _trayIcon?.ShowBalloonTip(
            2500,
            "CleanSnap Ready",
            $"Press {_settings.FormatHotkeyDisplay()} to capture a region.\nSaving to {_settings.SaveFolder}",
            WinForms.ToolTipIcon.None);
    }

    private void InitializeTrayIcon()
    {
        _trayIconGraphic = TrayIconFactory.CreateTrayIcon();
        var menu = new WinForms.ContextMenuStrip();

        _captureMenuItem = new WinForms.ToolStripMenuItem($"Capture Region ({_settings.FormatHotkeyDisplay()})");
        _captureMenuItem.Font = new Font(_captureMenuItem.Font, System.Drawing.FontStyle.Bold);
        _captureMenuItem.Click += (_, _) => Dispatcher.BeginInvoke(() => StartRegionCapture(delayMs: 140));
        menu.Items.Add(_captureMenuItem);

        var openFolderItem = new WinForms.ToolStripMenuItem("Open Screenshots Folder");
        openFolderItem.Click += (_, _) => ScreenshotStorageService.OpenFolder(_settings.EnsureSaveFolder());
        menu.Items.Add(openFolderItem);

        _recentMenuItem = new WinForms.ToolStripMenuItem("Recent Captures");
        _recentMenuItem.DropDownOpening += (_, _) => RebuildRecentCapturesMenu();
        menu.Items.Add(_recentMenuItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());

        var cornerMenu = new WinForms.ToolStripMenuItem("Preview Corner");
        var cornerItems = new (string Label, string Key)[]
        {
            ("Bottom-Left", "BottomLeft"),
            ("Bottom-Right", "BottomRight"),
            ("Top-Left", "TopLeft"),
            ("Top-Right", "TopRight")
        };
        foreach (var (label, key) in cornerItems)
        {
            var ci = new WinForms.ToolStripMenuItem(label) { Tag = key };
            ci.Click += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                _settings.OverlayCorner = key;
                _settings.Save();
                _overlayManager.ReflowForSettings(_settings);
            });
            cornerMenu.DropDownItems.Add(ci);
        }
        cornerMenu.DropDownOpening += (_, _) =>
        {
            string current = AppSettings.NormalizeCorner(_settings.OverlayCorner);
            foreach (WinForms.ToolStripMenuItem ci in cornerMenu.DropDownItems)
                ci.Checked = string.Equals(ci.Tag as string, current, StringComparison.OrdinalIgnoreCase);
        };
        menu.Items.Add(cornerMenu);

        var dismissAllItem = new WinForms.ToolStripMenuItem("Dismiss Quick Access Previews");
        dismissAllItem.Click += (_, _) => Dispatcher.BeginInvoke(() => _overlayManager.DismissAllOverlays());
        menu.Items.Add(dismissAllItem);

        var closePinsItem = new WinForms.ToolStripMenuItem("Close All Pinned Windows");
        closePinsItem.Click += (_, _) => Dispatcher.BeginInvoke(() => _overlayManager.CloseAllPins());
        menu.Items.Add(closePinsItem);

        menu.Items.Add(new WinForms.ToolStripSeparator());

        var onboardingItem = new WinForms.ToolStripMenuItem("Welcome Setup...");
        onboardingItem.Click += (_, _) => Dispatcher.BeginInvoke(OpenOnboarding);
        menu.Items.Add(onboardingItem);

        var settingsItem = new WinForms.ToolStripMenuItem("Settings...");
        settingsItem.Click += (_, _) => Dispatcher.BeginInvoke(OpenSettings);
        menu.Items.Add(settingsItem);

        var quitItem = new WinForms.ToolStripMenuItem("Quit CleanSnap");
        quitItem.Click += (_, _) => Dispatcher.BeginInvoke(() => Shutdown());
        menu.Items.Add(quitItem);

        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = _trayIconGraphic,
            Text = TruncateTrayTooltip($"CleanSnap — {_settings.FormatHotkeyDisplay()}"),
            ContextMenuStrip = menu,
            Visible = true
        };

        // Single left-click on tray icon launches capture immediately
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == WinForms.MouseButtons.Left)
                Dispatcher.BeginInvoke(() => StartRegionCapture(delayMs: 60));
        };
    }

    private void RebuildRecentCapturesMenu()
    {
        if (_recentMenuItem is null) return;
        _recentMenuItem.DropDownItems.Clear();

        if (_overlayManager.RecentCaptures.Count == 0)
        {
            var empty = new WinForms.ToolStripMenuItem("(No captures this session)") { Enabled = false };
            _recentMenuItem.DropDownItems.Add(empty);
            return;
        }

        foreach (var cap in _overlayManager.RecentCaptures)
        {
            string label = $"{cap.CapturedAt:HH:mm:ss}  ({cap.DimensionsText})";
            if (!string.IsNullOrEmpty(cap.SavedFilePath))
                label += $"  •  {Path.GetFileName(cap.SavedFilePath)}";

            var item = new WinForms.ToolStripMenuItem(label);

            var pinSub = new WinForms.ToolStripMenuItem("Pin to Screen");
            pinSub.Click += (_, _) => Dispatcher.BeginInvoke(() => _overlayManager.PinCapture(cap, _settings));
            item.DropDownItems.Add(pinSub);

            var copySub = new WinForms.ToolStripMenuItem("Copy Image");
            copySub.Click += (_, _) => Dispatcher.BeginInvoke(() => ScreenshotStorageService.CopyImageToClipboard(cap.Image));
            item.DropDownItems.Add(copySub);

            var showSub = new WinForms.ToolStripMenuItem("Show in Explorer");
            showSub.Click += (_, _) =>
            {
                string path = ScreenshotStorageService.EnsureFileOnDisk(cap, _settings);
                ScreenshotStorageService.ShowInExplorer(path);
            };
            item.DropDownItems.Add(showSub);

            _recentMenuItem.DropDownItems.Add(item);
        }
    }

    private async void StartRegionCapture(int delayMs)
    {
        if (_isCapturing) return;
        _isCapturing = true;

        try
        {
            if (delayMs > 0)
                await Task.Delay(delayMs);

            var snapshot = ScreenCaptureService.CaptureVirtualScreen();
            var overlay = new CaptureOverlayWindow(snapshot, _settings, recording: false);
            bool? accepted = overlay.ShowDialog();

            if (accepted == true && overlay.Result is { } target)
            {
                var bounds = target.Bounds;
                var capture = target.Window != 0
                    ? await ScreenCaptureService.CaptureWindowAsync(target.Window, _settings.AutoCorrectColors)
                    : ScreenCaptureService.CropRegion(snapshot, new Int32Rect(bounds.X - snapshot.VirtualLeft,
                        bounds.Y - snapshot.VirtualTop, bounds.Width, bounds.Height), _settings.AutoCorrectColors);
                HandleCaptureCompleted(capture);
            }
        }
        catch (Exception ex)
        {
            _trayIcon?.ShowBalloonTip(3000, "CleanSnap Capture Error", ex.Message, WinForms.ToolTipIcon.Error);
        }
        finally
        {
            _isCapturing = false;
        }
    }

    private void HandleCaptureCompleted(CaptureResult capture)
    {
        bool saved = false;
        bool copied = false;

        if (_settings.AutoSave)
        {
            try
            {
                ScreenshotStorageService.SaveToConfiguredFolder(capture, _settings);
                saved = true;
            }
            catch { }
        }

        if (_settings.AutoCopyToClipboard)
        {
            ScreenshotStorageService.CopyImageToClipboard(capture.Image);
            copied = true;
        }

        string? toast = (copied, saved) switch
        {
            (true, true) => "Copied & Saved",
            (true, false) => "Copied to clipboard",
            (false, true) => "Saved",
            _ => null
        };

        _overlayManager.ShowCapture(capture, _settings, toast);
    }

    private void ApplyUpdatedSettings()
    {
        _hotkeyHook.Configure(_settings);
        _overlayManager.ReflowForSettings(_settings);
        if (_captureMenuItem is not null)
            _captureMenuItem.Text = $"Capture Region ({_settings.FormatHotkeyDisplay()})";
        if (_trayIcon is not null)
            _trayIcon.Text = TruncateTrayTooltip($"CleanSnap — {_settings.FormatHotkeyDisplay()}");
    }

    private void OpenOnboarding()
    {
        if (_onboardingWindow is not null && _onboardingWindow.IsLoaded)
        {
            _onboardingWindow.Activate();
            return;
        }

        _onboardingWindow = new OnboardingWindow(_settings, _hotkeyHook);
        _onboardingWindow.Closed += (_, _) =>
        {
            if (_onboardingWindow.Completed)
            {
                ApplyUpdatedSettings();
                ShowReadyBalloon();
            }
            else if (!_settings.HasCompletedOnboarding)
            {
                // User closed window directly — save defaults so it doesn't nag on every reboot
                _settings.HasCompletedOnboarding = true;
                _settings.Save();
            }
            _onboardingWindow = null;
        };
        _onboardingWindow.Show();
        _onboardingWindow.Activate();
    }

    internal void OpenSettings()
    {
        if (_settingsWindow is not null && _settingsWindow.IsLoaded)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, _hotkeyHook);
        _settingsWindow.Closed += (_, _) =>
        {
            if (_settingsWindow.SettingsSaved)
                ApplyUpdatedSettings();
            _settingsWindow = null;
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private static string TruncateTrayTooltip(string text) =>
        text.Length <= 63 ? text : text[..63];

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkeyHook?.Dispose();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _trayIconGraphic?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }
}
