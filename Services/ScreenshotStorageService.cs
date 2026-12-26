using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using CleanSnap.Models;
using Microsoft.Win32;

namespace CleanSnap.Services;

public static class ScreenshotStorageService
{
    // Encoding and copying a full screen can take most of a second. One thread does both, so the UI
    // stays free, files get distinct names and the newest copy is the one left on the clipboard.
    private static readonly Lazy<DispatcherThread> Worker = new(() => new DispatcherThread("Save and copy"));
    private static DeskflowClipboard? _deskflow;

    internal static void Start() => Worker.Value.Wait(() =>
    {
        _deskflow = DeskflowClipboard.Listen();
    });

    /// <summary>Finishes pending saves and copies. Call once, when the app exits.</summary>
    internal static void Shutdown()
    {
        if (!Worker.IsValueCreated) return;
        Worker.Value.Wait(() => _deskflow?.Dispose());
        Worker.Value.Dispose();
    }

    /// <summary>Starts saving and returns at once. The result is false if the file could not be written.</summary>
    public static Task<bool> SaveInBackground(CaptureResult capture, AppSettings settings) => Worker.Value.Run(() =>
    {
        try
        {
            SaveToConfiguredFolder(capture, settings);
            return true;
        }
        catch
        {
            return false;
        }
    });

    private static string SaveToConfiguredFolder(CaptureResult capture, AppSettings settings)
    {
        string ext = settings.ImageFormat.Equals("JPEG", StringComparison.OrdinalIgnoreCase) ? "jpg" : "png";
        string path = NewCapturePath(settings, capture.CapturedAt, ext);
        WriteImage(capture, path, jpeg: ext == "jpg");
        capture.SavedFilePath = path;
        return path;
    }

    internal static string NewCapturePath(AppSettings settings, DateTime capturedAt, string ext)
    {
        string folder = settings.EnsureSaveFolder();
        string prefix = SanitizeFileNamePrefix(settings.FileNamePrefix);
        string stamp = capturedAt.ToString("yyyy-MM-dd 'at' HH.mm.ss");

        string path = Path.Combine(folder, $"{prefix} {stamp}.{ext}");
        int counter = 2;
        while (File.Exists(path))
        {
            path = Path.Combine(folder, $"{prefix} {stamp} ({counter}).{ext}");
            counter++;
        }

        return path;
    }

    /// <summary>Returns the capture's file, waiting for a save that is still running.</summary>
    public static string EnsureFileOnDisk(CaptureResult capture, AppSettings settings) =>
        Worker.Value.Wait(() => FindOrWriteFile(capture, settings));

    private static string FindOrWriteFile(CaptureResult capture, AppSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(capture.SavedFilePath) && File.Exists(capture.SavedFilePath))
            return capture.SavedFilePath;

        if (settings.AutoSave)
            return SaveToConfiguredFolder(capture, settings);

        string tempDir = Path.Combine(Path.GetTempPath(), "CleanSnap");
        Directory.CreateDirectory(tempDir);
        string tempPath = Path.Combine(tempDir, $"CleanSnap {capture.CapturedAt:yyyy-MM-dd HH.mm.ss.fff}.png");
        WriteImage(capture, tempPath, jpeg: false);
        capture.SavedFilePath = tempPath;
        return tempPath;
    }

    public static string? SaveAsDialog(CaptureResult capture, AppSettings settings, Window? owner = null)
    {
        string folder = settings.EnsureSaveFolder();
        string prefix = SanitizeFileNamePrefix(settings.FileNamePrefix);
        string defaultName = $"{prefix} {capture.CapturedAt:yyyy-MM-dd 'at' HH.mm.ss}";

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save Screenshot As",
            InitialDirectory = folder,
            FileName = defaultName,
            Filter = "PNG Image (*.png)|*.png|JPEG Image (*.jpg;*.jpeg)|*.jpg;*.jpeg",
            FilterIndex = settings.ImageFormat.Equals("JPEG", StringComparison.OrdinalIgnoreCase) ? 2 : 1,
            AddExtension = true
        };

        if (dialog.ShowDialog(owner) == true)
        {
            bool jpeg = Path.GetExtension(dialog.FileName).ToLowerInvariant() is ".jpg" or ".jpeg";
            Worker.Value.Wait(() =>
            {
                WriteImage(capture, dialog.FileName, jpeg);
                capture.SavedFilePath = dialog.FileName;
            });
            return dialog.FileName;
        }

        return null;
    }

    private static void WriteImage(CaptureResult capture, string filePath, bool jpeg)
    {
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        if (!jpeg)
        {
            File.WriteAllBytes(filePath, capture.Png);
            return;
        }

        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(BitmapFrame.Create(capture.Image));
        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write);
        encoder.Save(fs);
    }

    private sealed record CopiedImage(WeakReference<BitmapSource> Image, uint ClipboardSequence);

    // Written by the worker and read by the keyboard hook, so both values change together.
    private static volatile CopiedImage? _copied;

    public static BitmapSource? GetCurrentCopiedImage() =>
        _copied is { } copied && copied.ClipboardSequence == NativeMethods.GetClipboardSequenceNumber()
            && copied.Image.TryGetTarget(out var image) ? image : null;

    private static System.Windows.DataObject CreateImageDataObject(CaptureResult capture)
    {
        var data = new System.Windows.DataObject();
        data.SetImage(capture.Image);

        // Also include PNG bytes so apps like Slack/Discord/Figma receive crisp lossless PNG
        data.SetData("PNG", new MemoryStream(capture.Png), false);

        return data;
    }

    /// <summary>Returns false if copying failed or another application copied something newer.</summary>
    public static Task<bool> CopyImageInBackground(CaptureResult capture) =>
        CopyImageInBackground(capture, NativeMethods.GetClipboardSequenceNumber());

    internal static Task<bool> CopyImageInBackground(CaptureResult capture, uint requestedAt) =>
        Worker.Value.Run(() => CopyImageToClipboard(capture, requestedAt));

    // Two captures can queue against the same clipboard. Let the newer one replace the first.
    internal static bool CanPublish(uint requestedAt, uint current, uint? lastImage) =>
        current == requestedAt || current == lastImage;

    private static bool CopyImageToClipboard(CaptureResult capture, uint requestedAt)
    {
        bool StillCurrent() => CanPublish(requestedAt, NativeMethods.GetClipboardSequenceNumber(), _copied?.ClipboardSequence);
        if (!StillCurrent()) return false;
        try
        {
            var data = CreateImageDataObject(capture);
            if (!StillCurrent()) return false;
            System.Windows.Clipboard.SetDataObject(data, true);
        }
        catch
        {
            if (!StillCurrent()) return false;
            try { System.Windows.Clipboard.SetImage(capture.Image); } catch { return false; }
        }

        _copied = new CopiedImage(new WeakReference<BitmapSource>(capture.Image), NativeMethods.GetClipboardSequenceNumber());
        return true;
    }

    public static void CopyFileToClipboard(string filePath)
    {
        if (!File.Exists(filePath)) return;
        try
        {
            var files = new StringCollection { filePath };
            System.Windows.Clipboard.SetFileDropList(files);
        }
        catch { }
    }

    public static void CopyFilePathToClipboard(string filePath)
    {
        try
        {
            System.Windows.Clipboard.SetText(filePath);
        }
        catch { }
    }

    public static void ShowInExplorer(string filePath)
    {
        try
        {
            if (File.Exists(filePath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"")
                {
                    UseShellExecute = true
                });
            }
            else
            {
                string? dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    OpenFolder(dir);
            }
        }
        catch { }
    }

    public static void OpenInDefaultViewer(string filePath)
    {
        if (!File.Exists(filePath)) return;
        try
        {
            Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true });
        }
        catch { }
    }

    public static void OpenFolder(string folderPath)
    {
        try
        {
            Directory.CreateDirectory(folderPath);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folderPath}\"")
            {
                UseShellExecute = true
            });
        }
        catch { }
    }

    /// <summary>Deletes the capture's file, after any save that is still running.</summary>
    public static Task DeleteInBackground(CaptureResult capture) =>
        Worker.Value.Run(() => TryDeleteFile(capture.SavedFilePath));

    public static bool TryDeleteFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return false;
        try
        {
            File.Delete(filePath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static System.Windows.DragDropEffects StartExternalFileDrag(
        DependencyObject source,
        CaptureResult capture,
        AppSettings settings)
    {
        var data = CreateFileDragData(capture, settings);
        return System.Windows.DragDrop.DoDragDrop(source, data, System.Windows.DragDropEffects.Copy);
    }

    internal static System.Windows.DataObject CreateFileDragData(CaptureResult capture, AppSettings settings)
    {
        string path = EnsureFileOnDisk(capture, settings);
        // Some drop targets attach both the file and any inline image they receive.
        var data = new System.Windows.DataObject();
        data.SetFileDropList(new StringCollection { path });
        return data;
    }

    private static string SanitizeFileNamePrefix(string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
            return "CleanSnap";
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(prefix.Trim().Where(c => !invalid.Contains(c)).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "CleanSnap" : cleaned;
    }
}
