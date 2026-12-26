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
    public static string SaveToConfiguredFolder(CaptureResult capture, AppSettings settings)
    {
        string ext = settings.ImageFormat.Equals("JPEG", StringComparison.OrdinalIgnoreCase) ? "jpg" : "png";
        string path = NewCapturePath(settings, capture.CapturedAt, ext);
        SaveBitmapToFile(capture.Image, path, ext == "jpg" ? "JPEG" : "PNG");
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

    public static string EnsureFileOnDisk(CaptureResult capture, AppSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(capture.SavedFilePath) && File.Exists(capture.SavedFilePath))
            return capture.SavedFilePath;

        if (settings.AutoSave)
            return SaveToConfiguredFolder(capture, settings);

        string tempDir = Path.Combine(Path.GetTempPath(), "CleanSnap");
        Directory.CreateDirectory(tempDir);
        string tempPath = Path.Combine(tempDir, $"CleanSnap {capture.CapturedAt:yyyy-MM-dd HH.mm.ss.fff}.png");
        SaveBitmapToFile(capture.Image, tempPath, "PNG");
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
            string format = Path.GetExtension(dialog.FileName).Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(dialog.FileName).Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                ? "JPEG"
                : "PNG";

            SaveBitmapToFile(capture.Image, dialog.FileName, format);
            capture.SavedFilePath = dialog.FileName;
            return dialog.FileName;
        }

        return null;
    }

    public static void SaveBitmapToFile(BitmapSource image, string filePath, string format)
    {
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        BitmapEncoder encoder = format.Equals("JPEG", StringComparison.OrdinalIgnoreCase)
            ? new JpegBitmapEncoder { QualityLevel = 92 }
            : new PngBitmapEncoder();

        encoder.Frames.Add(BitmapFrame.Create(image));
        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write);
        encoder.Save(fs);
    }

    private static WeakReference<BitmapSource>? _copiedImage;
    private static uint _copySequence;

    public static BitmapSource? GetCurrentCopiedImage()
    {
        if (_copySequence == 0 || _copySequence != NativeMethods.GetClipboardSequenceNumber())
            return null;

        return _copiedImage is not null && _copiedImage.TryGetTarget(out var image) ? image : null;
    }

    internal static System.Windows.DataObject CreateImageDataObject(BitmapSource image)
    {
        var data = new System.Windows.DataObject();
        data.SetImage(image);

        // Also include PNG bytes so apps like Slack/Discord/Figma receive crisp lossless PNG
        var pngStream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(pngStream);
        pngStream.Position = 0;
        data.SetData("PNG", pngStream, false);

        return data;
    }

    public static void CopyImageToClipboard(BitmapSource image)
    {
        try
        {
            var data = CreateImageDataObject(image);
            System.Windows.Clipboard.SetDataObject(data, true);
        }
        catch
        {
            // Clipboard can occasionally be locked by another process; retry once
            try { System.Windows.Clipboard.SetImage(image); } catch { return; }
        }

        _copySequence = NativeMethods.GetClipboardSequenceNumber();
        _copiedImage = new WeakReference<BitmapSource>(image);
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
        string path = EnsureFileOnDisk(capture, settings);
        var data = CreateImageDataObject(capture.Image);
        data.SetFileDropList(new StringCollection { path });
        return System.Windows.DragDrop.DoDragDrop(source, data, System.Windows.DragDropEffects.Copy);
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
