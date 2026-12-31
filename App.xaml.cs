using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CleanSnap.Models;
using CleanSnap.Services;
using CleanSnap.Windows;
using WinForms = System.Windows.Forms;

namespace CleanSnap;

public partial class App : System.Windows.Application
{
    private SingleInstance? _instance;
    private DispatcherTimer? _quitWhenIdle;
    private AppSettings _settings = null!;
    private GlobalHotkeyHook _hotkeyHook = null!;
    private readonly MenuPasteHook _menuPasteHook = new();
    private DispatcherThread? _hookThread;
    private OverlayManager _overlayManager = null!;
    private WinForms.NotifyIcon? _trayIcon;
    private Icon? _trayIconGraphic;
    private WinForms.ToolStripMenuItem? _captureMenuItem;
    private WinForms.ToolStripMenuItem? _recentMenuItem;
    private SettingsWindow? _settingsWindow;
    private OnboardingWindow? _onboardingWindow;
    private bool _isCapturing;
    private bool _quitAfterSaving;
    private CancellationTokenSource? _recording;
    private Icon? _recordingIcon;
    private WinForms.ToolStripMenuItem _recordMenuItem = null!;
    private const string RecordLabel = $"Record Region ({CaptureShortcut.RecordLabel})";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool HasOption(string name) => e.Args.Contains(name, StringComparer.OrdinalIgnoreCase);
        bool takeOver = HasOption("--take-over");
        _instance = SingleInstance.Start(takeOver, () => Dispatcher.BeginInvoke(QuitWhenIdle));
        if (_instance is null)
        {
            Shutdown();
            return;
        }

        _settings = AppSettings.Load();
        _settings.EnsureSaveFolder();
        _overlayManager = new OverlayManager();
        ScreenshotStorageService.Start();

        _hotkeyHook = new GlobalHotkeyHook();
        _hotkeyHook.Configure(_settings);
        _hotkeyHook.HotkeyPressed += record => Dispatcher.BeginInvoke(() => StartCapture(record, delayMs: 0));
        _hotkeyHook.PastePressed += () =>
        {
            if (_settings.HidePreviewAfterPaste && ScreenshotStorageService.GetCurrentCopiedImage() is { } image)
                Dispatcher.BeginInvoke(() => _overlayManager.DismissPreviewForImage(image));
        };
        _menuPasteHook.Pasted += image => Dispatcher.BeginInvoke(() => _overlayManager.DismissPreviewForImage(image));
        // Windows holds every keystroke and mouse event until the hooks answer, so they must never wait for the UI.
        _hookThread = new DispatcherThread("Input hooks", ThreadPriority.Highest);
        _hookThread.Wait(() => _hotkeyHook.Install());
        _hookThread.Wait(() => _menuPasteHook.SetEnabled(_settings.HidePreviewAfterPaste));

        InitializeTrayIcon();

        // The copy this one replaced may have been in another folder
        if (takeOver && StartupManager.IsRegisteredForStartup())
            StartupManager.SetStartWithWindows(true);

        if (!_settings.HasCompletedOnboarding || HasOption("--onboarding"))
        {
            OpenOnboarding();
        }
        else
        {
            ShowReadyBalloon(takeOver ? "CleanSnap Updated" : "CleanSnap Ready");
        }
    }

    /// <summary>Makes way for a newer copy without closing anything the user is looking at or recording.</summary>
    private void QuitWhenIdle()
    {
        _quitWhenIdle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _quitWhenIdle.Tick += (_, _) =>
        {
            if (!_isCapturing && Windows.Count == 0) Shutdown();
        };
        _quitWhenIdle.Start();
    }

    private void ShowReadyBalloon(string title = "CleanSnap Ready")
    {
        _trayIcon?.ShowBalloonTip(
            2500,
            title,
            $"Press {_settings.FormatHotkeyDisplay()} for a screenshot.\n{CaptureShortcut.RecordLabel} to start or stop recording.",
            WinForms.ToolTipIcon.None);
    }

    private void InitializeTrayIcon()
    {
        _trayIconGraphic = TrayIconFactory.CreateTrayIcon();
        var menu = new WinForms.ContextMenuStrip();

        _captureMenuItem = new WinForms.ToolStripMenuItem($"Capture Region ({_settings.FormatHotkeyDisplay()})");
        _captureMenuItem.Font = new Font(_captureMenuItem.Font, System.Drawing.FontStyle.Bold);
        _captureMenuItem.Click += (_, _) => Dispatcher.BeginInvoke(() => StartCapture(false, delayMs: 140));
        menu.Items.Add(_captureMenuItem);

        _recordingIcon = TrayIconFactory.CreateRecordingIcon();
        _recordMenuItem = new WinForms.ToolStripMenuItem(RecordLabel);
        _recordMenuItem.Click += (_, _) => Dispatcher.BeginInvoke(() => StartCapture(true, delayMs: 140));
        menu.Items.Add(_recordMenuItem);

        var openFolderItem = new WinForms.ToolStripMenuItem("Open Captures Folder");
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
        quitItem.Click += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_recording == null) Shutdown();
            else
            {
                _quitAfterSaving = true;
                StopRecording();
            }
        });
        menu.Items.Add(quitItem);

        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = _trayIconGraphic,
            Text = TruncateTrayTooltip($"CleanSnap — {_settings.FormatHotkeyDisplay()}"),
            ContextMenuStrip = menu,
            Visible = true
        };

        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == WinForms.MouseButtons.Left)
                Dispatcher.BeginInvoke(() => StartCapture(_recording != null, delayMs: 60));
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
            copySub.Click += (_, _) => ScreenshotStorageService.CopyImageInBackground(cap);
            item.DropDownItems.Add(copySub);

            var editSub = new WinForms.ToolStripMenuItem("Mark Up && Export…");
            editSub.Click += (_, _) => Dispatcher.BeginInvoke(() => new EditorWindow(cap, _settings).Show());
            item.DropDownItems.Add(editSub);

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

    private async void StartCapture(bool record, int delayMs)
    {
        if (record && _recording != null)
        {
            StopRecording();
            return;
        }
        if (_isCapturing) return;
        _isCapturing = true;
        try
        {
            var (target, screenshot) = await SelectTargetAsync(record, delayMs);
            if (target == null) return;

            if (record)
                await RecordAsync(target.Value);
            else
            {
                uint? copyAt = _settings.AutoCopyToClipboard ? NativeMethods.GetClipboardSequenceNumber() : null;
                screenshot ??= await ScreenCaptureService.CaptureWindowAsync(target.Value.Window,
                    _settings.AutoCorrectColors, _settings.WindowShadow);
                HandleCaptureCompleted(screenshot, copyAt);
            }
        }
        catch (Exception ex)
        {
            _trayIcon?.ShowBalloonTip(3000, record ? "Recording failed" : "Capture failed",
                ex.Message, WinForms.ToolTipIcon.Error);
        }
        finally
        {
            _isCapturing = false;
            if (_quitAfterSaving) Shutdown();
        }
    }

    private async Task<(CaptureTarget? Target, CaptureResult? Screenshot)> SelectTargetAsync(bool record, int delayMs)
    {
        CaptureOverlayWindow? overlay = null;
        VirtualScreenSnapshot snapshot;
        bool completed;
        bool cancelled = false;
        bool pendingWindow = false;
        _hotkeyHook.BeginSelection(key => Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
        {
            if (key == SelectionKey.Escape) cancelled = true;
            if (overlay is { IsVisible: true }) overlay.HandleSelectionKey(key);
            else if (overlay == null && key == SelectionKey.SpaceDown) pendingWindow = !pendingWindow;
        })));
        try
        {
            if (delayMs > 0) await Task.Delay(delayMs);
            if (cancelled) return (null, null);
            snapshot = ScreenCaptureService.CaptureVirtualScreen();
            overlay = new CaptureOverlayWindow(snapshot, _settings, record);
            if (pendingWindow) overlay.Loaded += (_, _) => overlay.HandleSelectionKey(SelectionKey.SpaceDown);
            if (overlay.ShowDialog() != true) return (null, null);
        }
        finally
        {
            completed = _hotkeyHook.EndSelection();
        }
        if (!completed || overlay.Result is not { } target) return (null, null);
        if (record || target.Window != 0) return (target, null);

        var bounds = target.Bounds;
        var crop = new Int32Rect(bounds.X - snapshot.VirtualLeft, bounds.Y - snapshot.VirtualTop,
            bounds.Width, bounds.Height);
        return (target, ScreenCaptureService.CropRegion(snapshot, crop, _settings.AutoCorrectColors));
    }

    private async Task RecordAsync(CaptureTarget target)
    {
        string path = ScreenshotStorageService.NewCapturePath(_settings, DateTime.Now, "mp4");
        using var stop = new CancellationTokenSource();
        _recording = stop;
        try
        {
            _captureMenuItem!.Enabled = false;
            _recordMenuItem.Text = $"Stop Recording ({CaptureShortcut.RecordLabel})";
            _trayIcon!.Icon = _recordingIcon;
            _trayIcon.Text = $"Recording — {CaptureShortcut.RecordLabel} or click to stop";

            // Let the compositor retire the selection overlay before reading live screen pixels.
            await Task.Delay(100);
            if (stop.IsCancellationRequested) return;
            bool saved = await Task.Run(() => VideoRecorder.RecordAsync(target, path, _settings.WindowShadow, stop.Token));
            if (saved && !_quitAfterSaving)
            {
                if (!stop.IsCancellationRequested)
                    _trayIcon.ShowBalloonTip(3000, "Window changed — recording saved", path, WinForms.ToolTipIcon.None);
                try { new EditorWindow(path).Show(); }
                catch (Exception ex)
                {
                    _trayIcon.ShowBalloonTip(5000, "Recording saved, but the editor could not open",
                        $"{path}\n{ex.Message}", WinForms.ToolTipIcon.Warning);
                }
            }
        }
        finally
        {
            _recording = null;
            _captureMenuItem!.Enabled = true;
            _recordMenuItem.Enabled = true;
            _recordMenuItem.Text = RecordLabel;
            _trayIcon!.Icon = _trayIconGraphic;
            _trayIcon.Text = TruncateTrayTooltip($"CleanSnap — {_settings.FormatHotkeyDisplay()}");
        }
    }

    private void StopRecording()
    {
        _recording?.Cancel();
        _recordMenuItem.Enabled = false;
        _recordMenuItem.Text = "Saving recording…";
        _trayIcon!.Text = "CleanSnap — Saving recording…";
    }

    private void HandleCaptureCompleted(CaptureResult capture, uint? copyAt)
    {
        var no = Task.FromResult(false);
        var saving = _settings.AutoSave ? ScreenshotStorageService.SaveInBackground(capture, _settings) : no;
        var copying = copyAt.HasValue ? ScreenshotStorageService.CopyImageInBackground(capture, copyAt.Value) : no;

        // Show the preview now; its message waits until the file and clipboard are really ready.
        if (_overlayManager.ShowCapture(capture, _settings) is { } preview)
            ConfirmCapture(preview, saving, copying);
    }

    private static async void ConfirmCapture(QuickAccessOverlayWindow preview, Task<bool> saving, Task<bool> copying)
    {
        string? toast = (await copying, await saving) switch
        {
            (true, true) => "Copied & Saved",
            (true, false) => "Copied to clipboard",
            (false, true) => "Saved",
            _ => null
        };

        if (toast is not null)
            preview.ShowToast(toast);
    }

    private void ApplyUpdatedSettings()
    {
        _hookThread!.Wait(() => _hotkeyHook.Configure(_settings));
        _hookThread.Wait(() => _menuPasteHook.SetEnabled(_settings.HidePreviewAfterPaste));
        _overlayManager.ReflowForSettings(_settings);
        if (_captureMenuItem is not null)
            _captureMenuItem.Text = $"Capture Region ({_settings.FormatHotkeyDisplay()})";
        if (_trayIcon is not null && _recording == null)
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
        _recording?.Cancel();
        _hookThread?.Wait(() => _hotkeyHook.Dispose());
        _hookThread?.Wait(() => _menuPasteHook.Dispose());
        _hookThread?.Dispose();
        ScreenshotStorageService.Shutdown();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _trayIconGraphic?.Dispose();
        _recordingIcon?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
