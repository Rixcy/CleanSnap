using System.IO;
using System.Text.Json;

namespace CleanSnap.Models;

public sealed class AppSettings
{
    public bool HasCompletedOnboarding { get; set; } = false;
    public string SaveFolder { get; set; } = DefaultSaveFolder;
    public bool AutoSave { get; set; } = true;
    public bool AutoCopyToClipboard { get; set; } = true;
    public bool AutoCorrectColors { get; set; } = false;
    public bool WindowShadow { get; set; } = true;
    public bool ShowQuickAccessOverlay { get; set; } = true;
    public bool HidePreviewAfterPaste { get; set; }
    public string OverlayCorner { get; set; } = "BottomLeft"; // BottomLeft, BottomRight, TopLeft, TopRight
    public bool ShowMagnifierLoupe { get; set; } = true;
    public bool ShowGuidelines { get; set; } = true;
    public int AutoDismissSeconds { get; set; } = 0; // 0 = keep showing until dismissed
    public string ImageFormat { get; set; } = "PNG"; // PNG or JPEG
    public string FileNamePrefix { get; set; } = "CleanSnap";
    public bool StartWithWindows { get; set; } = false;

    // Hotkey settings: default Win + Shift + S (VK_S = 0x53)
    public bool HotkeyWin { get; set; } = true;
    public bool HotkeyCtrl { get; set; } = false;
    public bool HotkeyAlt { get; set; } = false;
    public bool HotkeyShift { get; set; } = true;
    public int HotkeyVirtualKey { get; set; } = 0x53; // 'S'

    internal CaptureShortcut ScreenshotShortcut
    {
        get => new(HotkeyVirtualKey, HotkeyWin, HotkeyCtrl, HotkeyAlt, HotkeyShift);
        set => (HotkeyVirtualKey, HotkeyWin, HotkeyCtrl, HotkeyAlt, HotkeyShift) = value;
    }

    // Leave the screenshot shortcut to the other computer while Deskflow is controlling it
    public bool ShareHotkeyWithDeskflow { get; set; }

    public static string DefaultSaveFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "screenshots");

    public static string SettingsFilePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CleanSnap", "settings.json");

    public string FormatHotkeyDisplay()
    {
        var parts = new List<string>();
        if (HotkeyWin) parts.Add("Win");
        if (HotkeyCtrl) parts.Add("Ctrl");
        if (HotkeyAlt) parts.Add("Alt");
        if (HotkeyShift) parts.Add("Shift");
        parts.Add(VirtualKeyToDisplayName(HotkeyVirtualKey));
        return string.Join(" + ", parts);
    }

    public static string VirtualKeyToDisplayName(int vk)
    {
        if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
        if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
        if (vk >= 0x70 && vk <= 0x87) return $"F{vk - 0x6F}";
        return vk switch
        {
            0x2C => "PrtSc",
            0x20 => "Space",
            0x09 => "Tab",
            0x0D => "Enter",
            0x2D => "Insert",
            0x2E => "Delete",
            0x24 => "Home",
            0x23 => "End",
            0x21 => "PgUp",
            0x22 => "PgDn",
            0xC0 => "`",
            0xBD => "-",
            0xBB => "=",
            0xDB => "[",
            0xDD => "]",
            _ => $"0x{vk:X2}"
        };
    }

    public string EnsureSaveFolder()
    {
        var folder = string.IsNullOrWhiteSpace(SaveFolder) ? DefaultSaveFolder : SaveFolder.Trim();
        try
        {
            Directory.CreateDirectory(folder);
            return folder;
        }
        catch
        {
            Directory.CreateDirectory(DefaultSaveFolder);
            return DefaultSaveFolder;
        }
    }

    public bool IsRightCorner =>
        OverlayCorner.Equals("BottomRight", StringComparison.OrdinalIgnoreCase) ||
        OverlayCorner.Equals("TopRight", StringComparison.OrdinalIgnoreCase);

    public bool IsTopCorner =>
        OverlayCorner.Equals("TopLeft", StringComparison.OrdinalIgnoreCase) ||
        OverlayCorner.Equals("TopRight", StringComparison.OrdinalIgnoreCase);

    public static string NormalizeCorner(string? corner) => corner switch
    {
        "BottomRight" => "BottomRight",
        "TopLeft" => "TopLeft",
        "TopRight" => "TopRight",
        _ => "BottomLeft"
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded is not null)
                {
                    if (string.IsNullOrWhiteSpace(loaded.SaveFolder))
                        loaded.SaveFolder = DefaultSaveFolder;
                    if (string.IsNullOrWhiteSpace(loaded.FileNamePrefix))
                        loaded.FileNamePrefix = "CleanSnap";
                    if (loaded.ImageFormat != "PNG" && loaded.ImageFormat != "JPEG")
                        loaded.ImageFormat = "PNG";
                    // An older custom screenshot binding can overlap the new global recording key.
                    if (loaded.ScreenshotShortcut == CaptureShortcut.Record)
                        loaded.HotkeyVirtualKey = 0x53;
                    loaded.OverlayCorner = NormalizeCorner(loaded.OverlayCorner);
                    // Preserve existing users who saved settings before HasCompletedOnboarding existed
                    if (!json.Contains(nameof(HasCompletedOnboarding), StringComparison.Ordinal))
                        loaded.HasCompletedOnboarding = true;
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults on corrupt settings file
        }

        return new AppSettings();
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(SettingsFilePath)!;
        Directory.CreateDirectory(dir);
        var options = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(SettingsFilePath, JsonSerializer.Serialize(this, options));
    }
}
